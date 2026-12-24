namespace GridEye.Api.DTOs;

public class ObjectDetectionDto
{
    public string ClassName { get; set; } = string.Empty;

    public double Confidence { get; set; }

    public string? SeatId { get; set; }

    public BoundingBoxDto? BoundingBox { get; set; }
}
