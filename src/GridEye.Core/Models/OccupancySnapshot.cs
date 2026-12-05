namespace GridEye.Core.Models;

/// <summary>
/// Periodic aggregate occupancy count and detection telemetry snapshot.
/// </summary>
public class OccupancySnapshot
{
    public long SnapshotId { get; set; }
    public string CameraId { get; set; } = string.Empty;
    public int StudyAreaId { get; set; }
    public int TotalSeats { get; set; }
    public int OccupiedCount { get; set; }
    public int FreeCount { get; set; }
    public int ItemsLeftBehindCount { get; set; }
    public int UnknownCount { get; set; }
    public int PeopleDetected { get; set; }
    public int BagsDetected { get; set; }
    public long? FrameNumber { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
