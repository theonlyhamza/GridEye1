using GridEye.Core.Enums;
using GridEye.Core.Models;
using GridEye.Core.Seats;

namespace GridEye.TestSupport;

/// <summary>
/// Builders and factory helpers shared across GridEye test suites.
/// </summary>
public static class TestFixtures
{
    public static readonly DateTimeOffset BaseTimeUtc = new(2026, 10, 30, 10, 0, 0, TimeSpan.Zero);

    public static Seat CreateSeat(
        string seatId = "A1",
        string cameraId = "CAM01",
        SeatStatus initialStatus = SeatStatus.Free,
        int x = 40,
        int y = 70,
        int width = 160,
        int height = 160) =>
        new()
        {
            SeatId = seatId,
            StudyAreaId = 1,
            CameraId = cameraId,
            Label = $"Desk {seatId}",
            RectX = x,
            RectY = y,
            RectWidth = width,
            RectHeight = height,
            CurrentStatus = initialStatus,
            StatusChangedAtUtc = BaseTimeUtc,
            LastUpdatedUtc = BaseTimeUtc,
            IsActive = true
        };

    public static SeatManager CreateManagerWithDefaultSeats(SeatStatus initialStatus = SeatStatus.Free)
    {
        var manager = new SeatManager();
        manager.AddSeat(CreateSeat("A1", "CAM01", initialStatus, 40, 70, 160, 160));
        manager.AddSeat(CreateSeat("A2", "CAM01", initialStatus, 240, 70, 160, 160));
        manager.AddSeat(CreateSeat("A3", "CAM01", initialStatus, 440, 70, 160, 160));
        return manager;
    }

    public static FrameObservation CreateObservation(
        DateTimeOffset timestampUtc,
        long frameNumber,
        string cameraId = "CAM01",
        IEnumerable<ObservedPerson>? people = null,
        IEnumerable<ObservedObject>? objects = null) =>
        new()
        {
            SchemaVersion = 1,
            CameraId = cameraId,
            TimestampUtc = timestampUtc,
            FrameNumber = frameNumber,
            FrameWidth = 640,
            FrameHeight = 480,
            People = people?.ToList() ?? new List<ObservedPerson>(),
            Objects = objects?.ToList() ?? new List<ObservedObject>()
        };
}
