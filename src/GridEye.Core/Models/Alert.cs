using GridEye.Core.Enums;

namespace GridEye.Core.Models;

/// <summary>
/// Staff-reviewable alert such as a possible unattended item on a seat.
/// </summary>
public class Alert
{
    public long AlertId { get; set; }
    public string SeatId { get; set; } = string.Empty;
    public string CameraId { get; set; } = string.Empty;
    public AlertType AlertType { get; set; } = AlertType.PossibleUnattendedItem;
    public AlertSeverity Severity { get; set; } = AlertSeverity.Medium;

    public byte SeverityScore
    {
        get => (byte)Severity;
        private set
        {
            if (Enum.IsDefined(typeof(AlertSeverity), (int)value))
                Severity = (AlertSeverity)value;
        }
    }
    public AlertStatus Status { get; set; } = AlertStatus.Open;
    public string Description { get; set; } = string.Empty;
    public string? DetectedItemClass { get; set; }
    public double? Confidence { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? VerifiedBy { get; set; }
    public DateTimeOffset? VerifiedAtUtc { get; set; }
    public string? ResolutionNotes { get; set; }
}
