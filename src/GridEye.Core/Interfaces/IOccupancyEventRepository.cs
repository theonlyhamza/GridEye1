using GridEye.Core.Models;

namespace GridEye.Core.Interfaces;

/// <summary>
/// Append-only repository contract for occupancy transition history.
/// Updates and deletions are intentionally excluded to preserve audit integrity.
/// </summary>
public interface IOccupancyEventRepository
{
    Task AddAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OccupancyEvent>> GetRecentBySeatAsync(string seatId, int limit = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OccupancyEvent>> GetByDateRangeAsync(DateTimeOffset startUtc, DateTimeOffset endUtc, string? cameraId = null, CancellationToken cancellationToken = default);
}
