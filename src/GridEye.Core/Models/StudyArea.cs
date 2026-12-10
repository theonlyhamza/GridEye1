namespace GridEye.Core.Models;

/// <summary>
/// Represents a physical study area or reading room monitored by cameras.
/// </summary>
public class StudyArea
{
    public int StudyAreaId { get; set; }
    public string AreaCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Floor { get; set; }
    public int Capacity { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
