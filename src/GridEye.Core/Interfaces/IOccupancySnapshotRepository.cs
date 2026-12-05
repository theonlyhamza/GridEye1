using GridEye.Core.Models;

namespace GridEye.Core.Interfaces;

/// <summary>
/// Data access contract for periodic occupancy telemetry snapshots.
/// </summary>
public interface IOccupancySnapshotRepository
{
    Task AddAsync(OccupancySnapshot snapshot, CancellationToken cancellationToken = default);
    Task<OccupancySnapshot?> GetLatestByCameraAsync(string cameraId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OccupancySnapshot>> GetByDateRangeAsync(DateTimeOffset startUtc, DateTimeOffset endUtc, int? studyAreaId = null, CancellationToken cancellationToken = default);
}
