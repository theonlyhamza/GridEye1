
namespace GridEye.Api.DTOs;

public class CameraFrameDto
{
    public string CameraId { get; set; } = string.Empty;

    public DateTimeOffset Timestamp { get; set; }

    public long FrameNumber { get; set; }

    public List<PersonDetectionDto> People { get; set; } = new();
}
