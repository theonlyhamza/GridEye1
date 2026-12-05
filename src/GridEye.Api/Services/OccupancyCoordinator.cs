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
            var evaluation = _engine.ProcessObservation(observation);

            if (!evaluation.IgnoredAsStale)
            {
                lock (_dsaReadLock)
                {
                    _slidingWindow.Record(observation.TimestampUtc, evaluation.Counts.Occupied);
                }
                _latestCameraTelemetry[observation.CameraId] = (
                    observation.People.Count,
                    observation.Objects.Count,
                    observation.FrameNumber);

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

                foreach (var alert in evaluation.RaisedAlerts)
                {
                    await unitOfWork.Alerts.AddAsync(alert, cancellationToken);
                }

                await unitOfWork.SaveChangesAsync(cancellationToken);

                lock (_dsaReadLock)
                {
                    foreach (var alert in evaluation.RaisedAlerts)
                    {
                        _triageQueue.TryEnqueue(alert);
                    }
                }
            }

            return new FrameIngestOutcome(evaluation, evaluation.RaisedAlerts);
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

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var camera = await unitOfWork.Cameras.GetByIdAsync(request.CameraId, cancellationToken);
            if (camera is null)
                return (false, Array.Empty<Seat>());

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
                    _seatManager.AddSeat(newSeat);
                    updatedSeats.Add(newSeat);
                }
                else
                {
                    existing.StudyAreaId = studyAreaId;
                    existing.CameraId = camera.CameraId;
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

                    _seatManager.RemoveSeat(existing.SeatId);
                    _seatManager.AddSeat(existing);
                    updatedSeats.Add(existing);
                }
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            return (true, updatedSeats);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AlertActionOutcome> UpdateAlertStatusAsync(
        long alertId,
        AlertStatus targetStatus,
        AlertActionRequestDto request,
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
                request.StaffId.Trim(),
                nowUtc,
                request.Notes?.Trim(),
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
        CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(unitOfWork, cancellationToken);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var timeoutEval = _engine.EvaluateCameraTimeouts(utcNow);

            foreach (var evt in timeoutEval.Transitions)
            {
                await unitOfWork.Seats.UpdateStatusAsync(evt.SeatId, evt.NewStatus, evt.RecordedAtUtc, cancellationToken);
                await unitOfWork.OccupancyEvents.AddAsync(evt, cancellationToken);
                await unitOfWork.Cameras.UpdateHeartbeatAsync(evt.CameraId, CameraStatus.Offline, evt.RecordedAtUtc, cancellationToken);
            }

            var cameras = await unitOfWork.Cameras.GetAllAsync(cancellationToken);
            foreach (var camera in cameras)
            {
                var seats = _seatManager.GetSeatsByCamera(camera.CameraId);
                if (seats.Count == 0) continue;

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
