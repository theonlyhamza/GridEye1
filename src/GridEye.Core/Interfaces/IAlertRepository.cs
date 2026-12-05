using GridEye.Core.Enums;
using GridEye.Core.Models;

namespace GridEye.Core.Interfaces;

/// <summary>
/// Data access contract for staff-reviewable alerts.
/// </summary>
public interface IAlertRepository
{
    Task<Alert?> GetByIdAsync(long alertId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Alert>> GetOpenAlertsAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Alert alert, CancellationToken cancellationToken = default);
    Task UpdateVerificationAsync(long alertId, AlertStatus status, string verifiedBy, DateTimeOffset verifiedAtUtc, string? notes = null, CancellationToken cancellationToken = default);
}
