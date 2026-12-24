namespace GridEye.Api.DTOs;

public class SeatCalibrationRequestDto
{
    public string CameraId { get; set; } = string.Empty;
    public int? StudyAreaId { get; set; }
    public List<CalibratedSeatDto> Seats { get; set; } = new();
}

public class CalibratedSeatDto
{
    public string SeatId { get; set; } = string.Empty;
    public string? Label { get; set; }
    public int RectX { get; set; }
    public int RectY { get; set; }
    public int RectWidth { get; set; }
    public int RectHeight { get; set; }
}
