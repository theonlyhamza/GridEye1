namespace GridEye.Core.Interfaces;

/// <summary>
/// Coordinates persistence across GridEye repositories as a single atomic unit of work.
/// </summary>
public interface IUnitOfWork
{
    IStudyAreaRepository StudyAreas { get; }
    ICameraRepository Cameras { get; }
    ISeatRepository Seats { get; }
    IOccupancyEventRepository OccupancyEvents { get; }
    IOccupancySnapshotRepository OccupancySnapshots { get; }
    IAlertRepository Alerts { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
