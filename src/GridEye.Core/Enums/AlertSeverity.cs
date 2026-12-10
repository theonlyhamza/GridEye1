namespace GridEye.Core.Enums;

/// <summary>
/// Severity levels for GridEye alerts, aligned with database SeverityScore (1..4).
/// </summary>
public enum AlertSeverity
{
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4
}
