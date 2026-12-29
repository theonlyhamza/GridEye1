using GridEye.Api.DTOs;
using GridEye.Core.Algorithms;
using GridEye.Core.Enums;
using GridEye.Core.Interfaces;
using GridEye.Core.Models;
using GridEye.Core.Seats;

namespace GridEye.Api.Services;

public sealed record FrameIngestOutcome(
    OccupancyEvaluationResult Evaluation,
    IReadOnlyList<Alert> PersistedAlerts);

public sealed record AlertActionOutcome(
    bool Found,
    bool Conflict,
    Alert? Alert,
    string? ErrorMessage);

/// <summary>
/// Thread-safe singleton coordinator connecting incoming frame observations,
/// DSA state/analytics structures, and database persistence via IUnitOfWork.
/// </summary>
public sealed class OccupancyCoordinator
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _dsaReadLock = new();
    private readonly SeatManager _seatManager;
    private readonly OccupancyEngine _engine;
    private readonly SlidingWindowStats _slidingWindow;
    private readonly AlertTriageQueue _triageQueue;
    private readonly Dictionary<string, (int People, int Bags, long FrameNumber)> _latestCameraTelemetry =
        new(StringComparer.OrdinalIgnoreCase);

    private bool _initialized;

    public OccupancyCoordinator(
        SeatManager seatManager,
        OccupancyEngine engine,
        SlidingWindowStats slidingWindow,
        AlertTriageQueue triageQueue)
    {
        _seatManager = seatManager;
        _engine = engine;
        _slidingWindow = slidingWindow;
        _triageQueue = triageQueue;
    }

    public async Task EnsureInitializedAsync(IUnitOfWork unitOfWork, CancellationToken cancellationToken = default)
    {
        if (_initialized) return;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_initialized) return;

            var seats = await unitOfWork.Seats.GetAllActiveAsync(cancellationToken);
            foreach (var seat in seats)
            {
                _seatManager.AddSeat(seat);
            }

            var openAlerts = await unitOfWork.Alerts.GetOpenAlertsAsync(cancellationToken);
            var startedUtc = DateTimeOffset.UtcNow;
            foreach (var seat in seats)
                _engine.TrackCamera(seat.CameraId, startedUtc);

            lock (_dsaReadLock)
            {
                foreach (var alert in openAlerts)
                {
                    _triageQueue.TryEnqueue(alert);
                }
            }

            _initialized = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<FrameIngestOutcome> ProcessObservationAsync(
        FrameObservation observation,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(unitOfWork, cancellationToken);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var rollback = _engine.CreateCheckpoint(observation.CameraId);
            var evaluation = _engine.ProcessObservation(observation);
            var newAlerts = new List<Alert>();

            if (!evaluation.IgnoredAsStale)
            {
                try
                {
                    await unitOfWork.Cameras.UpdateHeartbeatAsync(
                        observation.CameraId,
                        CameraStatus.Online,
                        observation.TimestampUtc,
                        cancellationToken);

                    foreach (var evt in evaluation.Transitions)
                    {
                        await unitOfWork.Seats.UpdateStatusAsync(evt.SeatId, evt.NewStatus, evt.RecordedAtUtc, cancellationToken);
                        await unitOfWork.OccupancyEvents.AddAsync(evt, cancellationToken);
                    }

                    var openAlerts = evaluation.Transitions.Count > 0
                        ? await unitOfWork.Alerts.GetOpenAlertsAsync(cancellationToken)
                        : Array.Empty<Alert>();

                    // The owner came back or the item was taken: close that seat's alert.
                    foreach (var evt in evaluation.Transitions.Where(e => e.NewStatus is SeatStatus.Free or SeatStatus.Occupied))
                    {
                        foreach (var open in openAlerts.Where(a => a.SeatId == evt.SeatId))
                        {
                            await unitOfWork.Alerts.UpdateVerificationAsync(
                                open.AlertId, AlertStatus.Resolved, "system", evt.RecordedAtUtc,
                                $"Seat became {evt.NewStatus}.", cancellationToken);
                        }
                    }

                    // Do not raise a second alert while one is still open for the seat.
                    newAlerts.AddRange(evaluation.RaisedAlerts.Where(a => openAlerts.All(o => o.SeatId != a.SeatId)));
                    foreach (var alert in newAlerts)
                        await unitOfWork.Alerts.AddAsync(alert, cancellationToken);

                    await unitOfWork.SaveChangesAsync(cancellationToken);
                }
                catch
                {
                    rollback();
                    throw;
                }

                _latestCameraTelemetry[observation.CameraId] = (
                    observation.People.Count,
                    observation.Objects.Count,
                    observation.FrameNumber);

                var remaining = evaluation.Transitions.Count > 0
                    ? await unitOfWork.Alerts.GetOpenAlertsAsync(cancellationToken)
                    : null;

                lock (_dsaReadLock)
                {
                    // Camera clocks can disagree. Sample the global window on the same clock as pruning.
                    _slidingWindow.Record(DateTimeOffset.UtcNow, evaluation.Counts.Occupied);
                    if (remaining is not null) ReplaceTriageQueue(remaining);
                }
            }

            return new FrameIngestOutcome(evaluation, newAlerts);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<(bool CameraFound, IReadOnlyList<Seat> Seats)> CalibrateSeatsAsync(
        SeatCalibrationRequestDto request,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(unitOfWork, cancellationToken);

        var rollback = new Stack<Action>();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var camera = await unitOfWork.Cameras.GetByIdAsync(request.CameraId, cancellationToken);
            if (camera is null)
                return (false, Array.Empty<Seat>());

            if (request.Seats.Any(r => r.RectX + r.RectWidth > camera.FrameWidth || r.RectY + r.RectHeight > camera.FrameHeight))
                throw new ArgumentException($"Seat rectangles must fit inside the {camera.FrameWidth}x{camera.FrameHeight} frame.");

            int studyAreaId = request.StudyAreaId ?? camera.StudyAreaId;
            var updatedSeats = new List<Seat>(request.Seats.Count);

            foreach (var item in request.Seats)
            {
                var existing = await unitOfWork.Seats.GetByIdAsync(item.SeatId, cancellationToken);
                var now = DateTimeOffset.UtcNow;

                decimal normX = Math.Round((decimal)item.RectX / camera.FrameWidth, 5);
                decimal normY = Math.Round((decimal)item.RectY / camera.FrameHeight, 5);
                decimal normW = Math.Round((decimal)item.RectWidth / camera.FrameWidth, 5);
                decimal normH = Math.Round((decimal)item.RectHeight / camera.FrameHeight, 5);

                if (existing is null)
                {
                    var newSeat = new Seat
                    {
                        SeatId = item.SeatId,
                        StudyAreaId = studyAreaId,
                        CameraId = camera.CameraId,
                        Label = string.IsNullOrWhiteSpace(item.Label) ? $"Desk {item.SeatId}" : item.Label.Trim(),
                        RectX = item.RectX,
                        RectY = item.RectY,
                        RectWidth = item.RectWidth,
                        RectHeight = item.RectHeight,
                        NormX = normX,
                        NormY = normY,
                        NormWidth = normW,
                        NormHeight = normH,
                        CurrentStatus = SeatStatus.Unknown,
                        StatusChangedAtUtc = now,
                        LastUpdatedUtc = now,
                        IsActive = true
                    };
                    await unitOfWork.Seats.AddAsync(newSeat, cancellationToken);
                    updatedSeats.Add(newSeat);
                }
                else
                {
                    if (!string.Equals(existing.CameraId, camera.CameraId, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException($"Seat '{item.SeatId}' belongs to another camera.");

                    // A repository may return the same instance held by SeatManager.
                    var before = (existing.StudyAreaId, existing.Label, existing.RectX, existing.RectY,
                        existing.RectWidth, existing.RectHeight, existing.NormX, existing.NormY,
                        existing.NormWidth, existing.NormHeight, existing.LastUpdatedUtc);
                    rollback.Push(() => (existing.StudyAreaId, existing.Label, existing.RectX, existing.RectY,
                        existing.RectWidth, existing.RectHeight, existing.NormX, existing.NormY,
                        existing.NormWidth, existing.NormHeight, existing.LastUpdatedUtc) = before);

                    existing.StudyAreaId = studyAreaId;
                    existing.Label = string.IsNullOrWhiteSpace(item.Label) ? existing.Label : item.Label.Trim();
                    existing.RectX = item.RectX;
                    existing.RectY = item.RectY;
                    existing.RectWidth = item.RectWidth;
                    existing.RectHeight = item.RectHeight;
                    existing.NormX = normX;
                    existing.NormY = normY;
                    existing.NormWidth = normW;
                    existing.NormHeight = normH;
                    existing.LastUpdatedUtc = now;

                    updatedSeats.Add(existing);
                }
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            rollback.Clear();
            foreach (var seat in updatedSeats)
            {
                _seatManager.RemoveSeat(seat.SeatId);
                _seatManager.AddSeat(seat);
            }
            return (true, updatedSeats);
        }
        catch
        {
            while (rollback.TryPop(out var restore)) restore();
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AlertActionOutcome> UpdateAlertStatusAsync(
        long alertId,
        AlertStatus targetStatus,
        string staffUserName,
        string? notes,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(unitOfWork, cancellationToken);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var alert = await unitOfWork.Alerts.GetByIdAsync(alertId, cancellationToken);
            if (alert is null)
                return new AlertActionOutcome(false, false, null, $"Alert {alertId} was not found.");

            if (alert.Status is AlertStatus.Verified or AlertStatus.Dismissed or AlertStatus.Resolved)
                return new AlertActionOutcome(true, true, alert, $"Alert {alertId} is already finalized with status '{alert.Status}'.");

            var nowUtc = DateTimeOffset.UtcNow;
            await unitOfWork.Alerts.UpdateVerificationAsync(
                alertId,
                targetStatus,
                staffUserName,
                nowUtc,
                notes?.Trim(),
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            // Rebuild triage heap from remaining open alerts in DB so dequeued/resolved items are removed.
            var remainingOpen = await unitOfWork.Alerts.GetOpenAlertsAsync(cancellationToken);
            lock (_dsaReadLock)
            {
                _triageQueue.Clear();
                foreach (var open in remainingOpen)
                {
                    _triageQueue.TryEnqueue(open);
                }
            }

            var updated = await unitOfWork.Alerts.GetByIdAsync(alertId, cancellationToken);
            return new AlertActionOutcome(true, false, updated, null);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RunPeriodicMaintenanceAsync(
        DateTimeOffset utcNow,
        IUnitOfWork unitOfWork,
        bool recordSnapshots = true,
        CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(unitOfWork, cancellationToken);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var rollback = _engine.CreateCheckpoint();
            try
            {
                var timeoutEval = _engine.EvaluateCameraTimeouts(utcNow);
                foreach (var evt in timeoutEval.Transitions)
                {
                    await unitOfWork.Seats.UpdateStatusAsync(evt.SeatId, evt.NewStatus, evt.RecordedAtUtc, cancellationToken);
                    await unitOfWork.OccupancyEvents.AddAsync(evt, cancellationToken);
                }

                // Mark silent cameras offline even when none of their seats changed.
                foreach (var listed in await unitOfWork.Cameras.GetAllAsync(cancellationToken))
                {
                    if (listed.Status == CameraStatus.Online &&
                        (listed.LastHeartbeatUtc is null || utcNow - listed.LastHeartbeatUtc > _engine.CameraLostTimeout))
                    {
                        await unitOfWork.Cameras.UpdateHeartbeatAsync(
                            listed.CameraId, CameraStatus.Offline, listed.LastHeartbeatUtc ?? utcNow, cancellationToken);
                    }
                }

                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch
            {
                rollback();
                throw;
            }

            if (!recordSnapshots) return;

            var cameras = await unitOfWork.Cameras.GetAllAsync(cancellationToken);
            foreach (var camera in cameras)
            {
                var seats = _seatManager.GetSeatsByCamera(camera.CameraId);
                // Offline cameras would only add misleading zero-occupancy samples.
                if (seats.Count == 0 || camera.Status != CameraStatus.Online) continue;

                int occupied = seats.Count(s => s.CurrentStatus == SeatStatus.Occupied);
                int free = seats.Count(s => s.CurrentStatus == SeatStatus.Free);
                int itemsLeft = seats.Count(s => s.CurrentStatus == SeatStatus.ItemsLeftBehind);
                int unknown = seats.Count(s => s.CurrentStatus == SeatStatus.Unknown);

                _latestCameraTelemetry.TryGetValue(camera.CameraId, out var telemetry);

                await unitOfWork.OccupancySnapshots.AddAsync(new OccupancySnapshot
                {
                    CameraId = camera.CameraId,
                    StudyAreaId = camera.StudyAreaId,
                    TotalSeats = seats.Count,
                    OccupiedCount = occupied,
                    FreeCount = free,
                    ItemsLeftBehindCount = itemsLeft,
                    UnknownCount = unknown,
                    PeopleDetected = telemetry.People,
                    BagsDetected = telemetry.Bags,
                    FrameNumber = telemetry.FrameNumber > 0 ? telemetry.FrameNumber : null,
                    RecordedAtUtc = utcNow
                }, cancellationToken);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void ReplaceTriageQueue(IReadOnlyList<Alert> openAlerts)
    {
        _triageQueue.Clear();
        foreach (var alert in openAlerts)
            _triageQueue.TryEnqueue(alert);
    }

    public SeatCounts GetLiveCounts() => _seatManager.GetCounts();

    public (int SampleCount, double AverageOccupied, int MaxOccupied, int WindowSeconds) GetWindowMetrics()
    {
        lock (_dsaReadLock)
        {
            _slidingWindow.Prune(DateTimeOffset.UtcNow);
            return (
                _slidingWindow.Count,
                Math.Round(_slidingWindow.CurrentAverage, 2),
                _slidingWindow.CurrentMax,
                (int)_slidingWindow.WindowDuration.TotalSeconds);
        }
    }

    public IReadOnlyList<Alert> DrainTriagePreview()
    {
        lock (_dsaReadLock)
        {
            var items = new List<Alert>(_triageQueue.Count);
            var temp = new List<Alert>(_triageQueue.Count);
            while (_triageQueue.TryDequeue(out var alert) && alert is not null)
            {
                items.Add(alert);
                temp.Add(alert);
            }

            foreach (var alert in temp)
            {
                _triageQueue.TryEnqueue(alert);
            }

            return items;
        }
    }
}
