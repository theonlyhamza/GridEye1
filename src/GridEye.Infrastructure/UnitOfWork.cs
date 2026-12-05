using GridEye.Core.Interfaces;
using GridEye.Infrastructure.Persistence;
using GridEye.Infrastructure.Repositories;

namespace GridEye.Infrastructure;

/// <summary>
/// Coordinates EF Core repositories over a single <see cref="GridEyeDbContext"/> unit of work.
/// </summary>
public sealed class UnitOfWork : IUnitOfWork
{
    private readonly GridEyeDbContext _db;

    public UnitOfWork(GridEyeDbContext db)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        StudyAreas = new StudyAreaRepository(_db);
        Cameras = new CameraRepository(_db);
        Seats = new SeatRepository(_db);
        OccupancyEvents = new OccupancyEventRepository(_db);
        OccupancySnapshots = new OccupancySnapshotRepository(_db);
        Alerts = new AlertRepository(_db);
    }

    public IStudyAreaRepository StudyAreas { get; }
    public ICameraRepository Cameras { get; }
    public ISeatRepository Seats { get; }
    public IOccupancyEventRepository OccupancyEvents { get; }
    public IOccupancySnapshotRepository OccupancySnapshots { get; }
    public IAlertRepository Alerts { get; }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        _db.SaveChangesAsync(cancellationToken);
}
