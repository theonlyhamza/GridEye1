using GridEye.Core.Enums;
using GridEye.Core.Interfaces;
using GridEye.Core.Models;

namespace GridEye.TestSupport;

/// <summary>
/// Shared in-memory fake UnitOfWork and repositories for unit testing without SQL Server.
/// </summary>
public sealed class InMemoryUnitOfWork : IUnitOfWork
{
    public InMemoryStudyAreaRepository StudyAreaStore { get; } = new();
    public InMemoryCameraRepository CameraStore { get; } = new();
    public InMemorySeatRepository SeatStore { get; } = new();
    public InMemoryOccupancyEventRepository OccupancyEventStore { get; } = new();
    public InMemoryOccupancySnapshotRepository OccupancySnapshotStore { get; } = new();
    public InMemoryAlertRepository AlertStore { get; } = new();

    public IStudyAreaRepository StudyAreas => StudyAreaStore;
    public ICameraRepository Cameras => CameraStore;
    public ISeatRepository Seats => SeatStore;
    public IOccupancyEventRepository OccupancyEvents => OccupancyEventStore;
    public IOccupancySnapshotRepository OccupancySnapshots => OccupancySnapshotStore;
    public IAlertRepository Alerts => AlertStore;

    public int SaveChangesCalls { get; private set; }
    public Exception? SaveFailure { get; set; }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCalls++;
        if (SaveFailure is not null) return Task.FromException<int>(SaveFailure);
        return Task.FromResult(1);
    }
}

public sealed class InMemoryStudyAreaRepository : IStudyAreaRepository
{
    private readonly List<StudyArea> _items = new();
    private int _nextId = 1;

    public Task<StudyArea?> GetByIdAsync(int studyAreaId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_items.FirstOrDefault(a => a.StudyAreaId == studyAreaId));

    public Task<StudyArea?> GetByCodeAsync(string areaCode, CancellationToken cancellationToken = default) =>
        Task.FromResult(_items.FirstOrDefault(a => string.Equals(a.AreaCode, areaCode, StringComparison.OrdinalIgnoreCase)));

    public Task<IReadOnlyList<StudyArea>> GetAllActiveAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<StudyArea>>(_items.Where(a => a.IsActive).ToList());

    public Task AddAsync(StudyArea studyArea, CancellationToken cancellationToken = default)
    {
        if (studyArea.StudyAreaId == 0)
            studyArea.StudyAreaId = _nextId++;
        _items.Add(studyArea);
        return Task.CompletedTask;
    }
}

public sealed class InMemoryCameraRepository : ICameraRepository
{
    private readonly Dictionary<string, Camera> _items = new(StringComparer.OrdinalIgnoreCase);

    public Task<Camera?> GetByIdAsync(string cameraId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_items.GetValueOrDefault(cameraId));

    public Task<IReadOnlyList<Camera>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Camera>>(_items.Values.ToList());

    public Task AddAsync(Camera camera, CancellationToken cancellationToken = default)
    {
        _items[camera.CameraId] = camera;
        return Task.CompletedTask;
    }

    public Task UpdateHeartbeatAsync(string cameraId, CameraStatus status, DateTimeOffset heartbeatUtc, CancellationToken cancellationToken = default)
    {
        if (_items.TryGetValue(cameraId, out var cam))
        {
            cam.Status = status;
            cam.LastHeartbeatUtc = heartbeatUtc;
        }
        return Task.CompletedTask;
    }
}

public sealed class InMemorySeatRepository : ISeatRepository
{
    private readonly Dictionary<string, Seat> _items = new(StringComparer.OrdinalIgnoreCase);

    public Task<Seat?> GetByIdAsync(string seatId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_items.GetValueOrDefault(seatId));

    public Task<IReadOnlyList<Seat>> GetByCameraIdAsync(string cameraId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Seat>>(
            _items.Values.Where(s => string.Equals(s.CameraId, cameraId, StringComparison.OrdinalIgnoreCase)).ToList());

    public Task<IReadOnlyList<Seat>> GetAllActiveAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Seat>>(_items.Values.Where(s => s.IsActive).ToList());

    public Task AddAsync(Seat seat, CancellationToken cancellationToken = default)
    {
        _items[seat.SeatId] = seat;
        return Task.CompletedTask;
    }

    public Task UpdateStatusAsync(string seatId, SeatStatus newStatus, DateTimeOffset changedAtUtc, CancellationToken cancellationToken = default)
    {
        if (_items.TryGetValue(seatId, out var seat))
        {
            if (seat.CurrentStatus != newStatus)
            {
                seat.CurrentStatus = newStatus;
                seat.StatusChangedAtUtc = changedAtUtc;
            }
            seat.LastUpdatedUtc = changedAtUtc;
        }
        return Task.CompletedTask;
    }
}

public sealed class InMemoryOccupancyEventRepository : IOccupancyEventRepository
{
    private readonly List<OccupancyEvent> _events = new();
    private long _nextId = 1;

    public IReadOnlyList<OccupancyEvent> Items => _events;

    public Task AddAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken = default)
    {
        if (occupancyEvent.EventId == 0)
            occupancyEvent.EventId = _nextId++;
        _events.Add(occupancyEvent);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<OccupancyEvent>> GetRecentBySeatAsync(string seatId, int limit = 50, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<OccupancyEvent>>(
            _events.Where(e => string.Equals(e.SeatId, seatId, StringComparison.OrdinalIgnoreCase))
                   .OrderByDescending(e => e.RecordedAtUtc)
                   .Take(limit)
                   .ToList());

    public Task<IReadOnlyList<OccupancyEvent>> GetByDateRangeAsync(DateTimeOffset startUtc, DateTimeOffset endUtc, string? cameraId = null, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<OccupancyEvent>>(
            _events.Where(e => e.RecordedAtUtc >= startUtc && e.RecordedAtUtc <= endUtc
                               && (cameraId is null || string.Equals(e.CameraId, cameraId, StringComparison.OrdinalIgnoreCase)))
                   .OrderBy(e => e.RecordedAtUtc)
                   .ToList());
}

public sealed class InMemoryOccupancySnapshotRepository : IOccupancySnapshotRepository
{
    private readonly List<OccupancySnapshot> _snapshots = new();
    private long _nextId = 1;

    public Task AddAsync(OccupancySnapshot snapshot, CancellationToken cancellationToken = default)
    {
        if (snapshot.SnapshotId == 0)
            snapshot.SnapshotId = _nextId++;
        _snapshots.Add(snapshot);
        return Task.CompletedTask;
    }

    public Task<OccupancySnapshot?> GetLatestByCameraAsync(string cameraId, CancellationToken cancellationToken = default) =>
        Task.FromResult(
            _snapshots.Where(s => string.Equals(s.CameraId, cameraId, StringComparison.OrdinalIgnoreCase))
                      .OrderByDescending(s => s.RecordedAtUtc)
                      .FirstOrDefault());

    public Task<IReadOnlyList<OccupancySnapshot>> GetByDateRangeAsync(DateTimeOffset startUtc, DateTimeOffset endUtc, int? studyAreaId = null, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<OccupancySnapshot>>(
            _snapshots.Where(s => s.RecordedAtUtc >= startUtc && s.RecordedAtUtc <= endUtc
                                  && (!studyAreaId.HasValue || s.StudyAreaId == studyAreaId.Value))
                      .OrderBy(s => s.RecordedAtUtc)
                      .ToList());
}

public sealed class InMemoryAlertRepository : IAlertRepository
{
    private readonly List<Alert> _alerts = new();
    private long _nextId = 1;

    public Task<Alert?> GetByIdAsync(long alertId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_alerts.FirstOrDefault(a => a.AlertId == alertId));

    public Task<IReadOnlyList<Alert>> GetOpenAlertsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Alert>>(
            _alerts.Where(a => a.Status is AlertStatus.Open or AlertStatus.Acknowledged).ToList());

    public Task AddAsync(Alert alert, CancellationToken cancellationToken = default)
    {
        if (alert.AlertId == 0)
            alert.AlertId = _nextId++;
        _alerts.Add(alert);
        return Task.CompletedTask;
    }

    public Task UpdateVerificationAsync(long alertId, AlertStatus status, string verifiedBy, DateTimeOffset verifiedAtUtc, string? notes = null, CancellationToken cancellationToken = default)
    {
        var alert = _alerts.FirstOrDefault(a => a.AlertId == alertId);
        if (alert is not null)
        {
            alert.Status = status;
            alert.VerifiedBy = verifiedBy;
            alert.VerifiedAtUtc = verifiedAtUtc;
            alert.ResolutionNotes = notes;
        }
        return Task.CompletedTask;
    }
}
