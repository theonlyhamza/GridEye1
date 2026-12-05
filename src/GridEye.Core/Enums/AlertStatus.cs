namespace GridEye.Core.Enums;

/// <summary>
/// Lifecycle status of a staff-reviewable alert.
/// </summary>
public enum AlertStatus
{
    Open,
    Acknowledged,
    Verified,
    Dismissed,
    Resolved
}
