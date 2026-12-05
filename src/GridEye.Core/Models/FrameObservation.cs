namespace GridEye.Core.Models;

/// <summary>
/// Domain representation of the versioned JSON observation payload sent by the Python ML service.
/// </summary>
public class FrameObservation
{
    public int SchemaVersion { get; set; } = 1;
    public string CameraId { get; set; } = string.Empty;
    public DateTimeOffset TimestampUtc { get; set; }
    public long FrameNumber { get; set; }
    public int FrameWidth { get; set; } = 640;
    public int FrameHeight { get; set; } = 480;
    public IReadOnlyList<ObservedPerson> People { get; init; } = Array.Empty<ObservedPerson>();
    public IReadOnlyList<ObservedObject> Objects { get; init; } = Array.Empty<ObservedObject>();
}

/// <summary>
/// Temporary tracked person detection within a single frame observation.
/// </summary>
public sealed class ObservedPerson
{
    public int? TrackId { get; init; }
    public double Confidence { get; init; }
    public string? SeatId { get; init; }
    public BoundingBox? BoundingBox { get; init; }
}

/// <summary>
/// Detected carryable object (e.g., backpack, handbag, suitcase) within a frame observation.
/// </summary>
public sealed class ObservedObject
{
    public string ClassName { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public string? SeatId { get; init; }
    public BoundingBox? BoundingBox { get; init; }
}
