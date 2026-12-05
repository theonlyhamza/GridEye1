namespace GridEye.Api.DTOs;

public class PersonDetectionDto
{
    public int? TrackId { get; set; }

    public double Confidence { get; set; }

    public string? SeatId { get; set; }

    public BoundingBoxDto? BoundingBox { get; set; }
}
