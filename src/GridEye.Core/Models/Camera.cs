using GridEye.Core.Enums;

namespace GridEye.Core.Models;

/// <summary>
/// Represents a calibrated camera source monitoring a study area.
/// </summary>
public class Camera
{
    public string CameraId { get; set; } = string.Empty;
    public int StudyAreaId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? LocationDescription { get; set; }
    public int FrameWidth { get; set; } = 640;
    public int FrameHeight { get; set; } = 480;
    public CameraStatus Status { get; set; } = CameraStatus.Offline;
    public DateTimeOffset? LastHeartbeatUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
