using GridEye.Core.Enums;
using GridEye.Core.Interfaces;
using GridEye.Core.Models;
using GridEye.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GridEye.Infrastructure.Repositories;

public sealed class StudyAreaRepository : IStudyAreaRepository
{
    private readonly GridEyeDbContext _db;

    public StudyAreaRepository(GridEyeDbContext db) => _db = db;

    public Task<StudyArea?> GetByIdAsync(int studyAreaId, CancellationToken cancellationToken = default) =>
        _db.StudyAreas.AsNoTracking().FirstOrDefaultAsync(a => a.StudyAreaId == studyAreaId, cancellationToken);

    public Task<StudyArea?> GetByCodeAsync(string areaCode, CancellationToken cancellationToken = default) =>
        _db.StudyAreas.AsNoTracking().FirstOrDefaultAsync(a => a.AreaCode == areaCode, cancellationToken);

    public async Task<IReadOnlyList<StudyArea>> GetAllActiveAsync(CancellationToken cancellationToken = default) =>
        await _db.StudyAreas.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.StudyAreaId).ToListAsync(cancellationToken);

    public Task AddAsync(StudyArea studyArea, CancellationToken cancellationToken = default) =>
        _db.StudyAreas.AddAsync(studyArea, cancellationToken).AsTask();
}

public sealed class CameraRepository : ICameraRepository
{
    private readonly GridEyeDbContext _db;

    public CameraRepository(GridEyeDbContext db) => _db = db;

    public Task<Camera?> GetByIdAsync(string cameraId, CancellationToken cancellationToken = default) =>
        _db.Cameras.FirstOrDefaultAsync(c => c.CameraId == cameraId, cancellationToken);

    public async Task<IReadOnlyList<Camera>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await _db.Cameras.AsNoTracking().OrderBy(c => c.CameraId).ToListAsync(cancellationToken);

    public Task AddAsync(Camera camera, CancellationToken cancellationToken = default) =>
        _db.Cameras.AddAsync(camera, cancellationToken).AsTask();

    public async Task UpdateHeartbeatAsync(string cameraId, CameraStatus status, DateTimeOffset heartbeatUtc, CancellationToken cancellationToken = default)
    {
        var camera = await _db.Cameras.FirstOrDefaultAsync(c => c.CameraId == cameraId, cancellationToken);
        if (camera is not null)
        {
            camera.Status = status;
            camera.LastHeartbeatUtc = heartbeatUtc;
        }
    }
}

public sealed class SeatRepository : ISeatRepository
{
    private readonly GridEyeDbContext _db;

    public SeatRepository(GridEyeDbContext db) => _db = db;

    public Task<Seat?> GetByIdAsync(string seatId, CancellationToken cancellationToken = default) =>
        _db.Seats.FirstOrDefaultAsync(s => s.SeatId == seatId, cancellationToken);

    public async Task<IReadOnlyList<Seat>> GetByCameraIdAsync(string cameraId, CancellationToken cancellationToken = default) =>
        await _db.Seats.Where(s => s.CameraId == cameraId && s.IsActive).OrderBy(s => s.SeatId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Seat>> GetAllActiveAsync(CancellationToken cancellationToken = default) =>
        await _db.Seats.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.SeatId).ToListAsync(cancellationToken);

    public Task AddAsync(Seat seat, CancellationToken cancellationToken = default) =>
        _db.Seats.AddAsync(seat, cancellationToken).AsTask();

    public async Task UpdateStatusAsync(string seatId, SeatStatus newStatus, DateTimeOffset changedAtUtc, CancellationToken cancellationToken = default)
    {
        var seat = await _db.Seats.FirstOrDefaultAsync(s => s.SeatId == seatId, cancellationToken);
        if (seat is not null)
        {
            if (seat.CurrentStatus != newStatus)
            {
                seat.CurrentStatus = newStatus;
                seat.StatusChangedAtUtc = changedAtUtc;
            }
            seat.LastUpdatedUtc = changedAtUtc;
        }
    }
}

public sealed class OccupancyEventRepository : IOccupancyEventRepository
{
    private readonly GridEyeDbContext _db;

    public OccupancyEventRepository(GridEyeDbContext db) => _db = db;

    public Task AddAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken = default) =>
        _db.OccupancyEvents.AddAsync(occupancyEvent, cancellationToken).AsTask();

    public async Task<IReadOnlyList<OccupancyEvent>> GetRecentBySeatAsync(string seatId, int limit = 50, CancellationToken cancellationToken = default) =>
        await _db.OccupancyEvents
            .AsNoTracking()
            .Where(e => e.SeatId == seatId)
            .OrderByDescending(e => e.RecordedAtUtc)
            .ThenByDescending(e => e.EventId)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OccupancyEvent>> GetByDateRangeAsync(
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        string? cameraId = null,
        CancellationToken cancellationToken = default)
    {
        var query = _db.OccupancyEvents
            .AsNoTracking()
            .Where(e => e.RecordedAtUtc >= startUtc && e.RecordedAtUtc <= endUtc);

        if (!string.IsNullOrWhiteSpace(cameraId))
            query = query.Where(e => e.CameraId == cameraId);

        return await query
            .OrderByDescending(e => e.RecordedAtUtc)
            .ThenByDescending(e => e.EventId)
            .ToListAsync(cancellationToken);
    }
}

public sealed class OccupancySnapshotRepository : IOccupancySnapshotRepository
{
    private readonly GridEyeDbContext _db;

    public OccupancySnapshotRepository(GridEyeDbContext db) => _db = db;

    public Task AddAsync(OccupancySnapshot snapshot, CancellationToken cancellationToken = default) =>
        _db.OccupancySnapshots.AddAsync(snapshot, cancellationToken).AsTask();

    public Task<OccupancySnapshot?> GetLatestByCameraAsync(string cameraId, CancellationToken cancellationToken = default) =>
        _db.OccupancySnapshots
            .AsNoTracking()
            .Where(s => s.CameraId == cameraId)
            .OrderByDescending(s => s.RecordedAtUtc)
            .ThenByDescending(s => s.SnapshotId)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<OccupancySnapshot>> GetByDateRangeAsync(
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        int? studyAreaId = null,
        CancellationToken cancellationToken = default)
    {
        var query = _db.OccupancySnapshots
            .AsNoTracking()
            .Where(s => s.RecordedAtUtc >= startUtc && s.RecordedAtUtc <= endUtc);

        if (studyAreaId.HasValue)
            query = query.Where(s => s.StudyAreaId == studyAreaId.Value);

        return await query
            .OrderBy(s => s.RecordedAtUtc)
            .ToListAsync(cancellationToken);
    }
}

public sealed class AlertRepository : IAlertRepository
{
    private readonly GridEyeDbContext _db;

    public AlertRepository(GridEyeDbContext db) => _db = db;

    public Task<Alert?> GetByIdAsync(long alertId, CancellationToken cancellationToken = default) =>
        _db.Alerts.FirstOrDefaultAsync(a => a.AlertId == alertId, cancellationToken);

    public async Task<IReadOnlyList<Alert>> GetOpenAlertsAsync(CancellationToken cancellationToken = default) =>
        await _db.Alerts
            .AsNoTracking()
            .Where(a => a.Status == AlertStatus.Open || a.Status == AlertStatus.Acknowledged)
            .OrderByDescending(a => a.SeverityScore)
            .ThenBy(a => a.RecordedAtUtc)
            .ToListAsync(cancellationToken);

    public Task AddAsync(Alert alert, CancellationToken cancellationToken = default) =>
        _db.Alerts.AddAsync(alert, cancellationToken).AsTask();

    public async Task UpdateVerificationAsync(
        long alertId,
        AlertStatus status,
        string verifiedBy,
        DateTimeOffset verifiedAtUtc,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        var alert = await _db.Alerts.FirstOrDefaultAsync(a => a.AlertId == alertId, cancellationToken);
        if (alert is not null)
        {
            alert.Status = status;
            alert.VerifiedBy = verifiedBy;
            alert.VerifiedAtUtc = verifiedAtUtc;
            alert.ResolutionNotes = notes;
        }
    }
}
