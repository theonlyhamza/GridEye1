using GridEye.Core.Enums;
using GridEye.Core.Models;

namespace GridEye.Core.Interfaces;

/// <summary>
/// Data access contract for calibrated seats.
/// </summary>
public interface ISeatRepository
{
    Task<Seat?> GetByIdAsync(string seatId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Seat>> GetByCameraIdAsync(string cameraId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Seat>> GetAllActiveAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Seat seat, CancellationToken cancellationToken = default);
    Task UpdateStatusAsync(string seatId, SeatStatus newStatus, DateTimeOffset changedAtUtc, CancellationToken cancellationToken = default);
}
