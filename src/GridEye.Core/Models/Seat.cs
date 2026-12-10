using GridEye.Core.Enums;

namespace GridEye.Core.Models;

/// <summary>
/// Represents a calibrated seat region with its current state and bounding box.
/// </summary>
public class Seat
{
    public string SeatId { get; set; } = string.Empty;
    public int StudyAreaId { get; set; }
    public string CameraId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public int RectX { get; set; }
    public int RectY { get; set; }
    public int RectWidth { get; set; }
    public int RectHeight { get; set; }
    public decimal? NormX { get; set; }
    public decimal? NormY { get; set; }
    public decimal? NormWidth { get; set; }
    public decimal? NormHeight { get; set; }
    public SeatStatus CurrentStatus { get; set; } = SeatStatus.Unknown;
    public DateTimeOffset StatusChangedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastUpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public bool IsActive { get; set; } = true;

    public BoundingBox? GetBoundsOrDefault()
    {
        if (RectX < 0 || RectY < 0 || RectWidth <= 0 || RectHeight <= 0)
            return null;

        return new BoundingBox(RectX, RectY, RectWidth, RectHeight);
    }
}
