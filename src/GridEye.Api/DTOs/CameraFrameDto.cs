namespace GridEye.Api.DTOs;

public class CameraFrameDto
{
    public int SchemaVersion { get; set; } = 1;

    public string CameraId { get; set; } = string.Empty;

    public DateTimeOffset Timestamp { get; set; }

    public long FrameNumber { get; set; }

    public int FrameWidth { get; set; } = 640;

    public int FrameHeight { get; set; } = 480;

    public List<PersonDetectionDto> People { get; set; } = new();

    public List<ObjectDetectionDto> Objects { get; set; } = new();
}
