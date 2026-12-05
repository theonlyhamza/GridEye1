using GridEye.Core.Enums;
using GridEye.Core.Models;

namespace GridEye.Core.Interfaces;

/// <summary>
/// Data access contract for calibrated cameras.
/// </summary>
public interface ICameraRepository
{
    Task<Camera?> GetByIdAsync(string cameraId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Camera>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Camera camera, CancellationToken cancellationToken = default);
    Task UpdateHeartbeatAsync(string cameraId, CameraStatus status, DateTimeOffset heartbeatUtc, CancellationToken cancellationToken = default);
}
