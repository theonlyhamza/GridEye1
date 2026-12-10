using GridEye.Core.Enums;

namespace GridEye.Core.Models;

/// <summary>
/// Immutable historical record of a confirmed seat state transition.
/// </summary>
public class OccupancyEvent
{
    public long EventId { get; set; }
    public string SeatId { get; set; } = string.Empty;
    public string CameraId { get; set; } = string.Empty;
    public SeatStatus PreviousStatus { get; set; }
    public SeatStatus NewStatus { get; set; }
    public double? Confidence { get; set; }
    public long? FrameNumber { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
