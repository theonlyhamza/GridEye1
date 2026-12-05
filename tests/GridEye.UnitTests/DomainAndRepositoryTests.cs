using GridEye.Core.Enums;
using GridEye.Core.Models;
using GridEye.TestSupport;

namespace GridEye.UnitTests;

public class DomainAndRepositoryTests
{
    [Fact]
    public void BoundingBox_ComputesIntersectionAndLowerBodyRegion()
    {
        var boxA = new BoundingBox(100, 100, 100, 200);
        var boxB = new BoundingBox(150, 200, 100, 100);

        Assert.Equal(5000, boxA.IntersectionArea(boxB));
        Assert.Equal(0.5, boxA.OverlapRatioOver(boxB), precision: 6);

        var lower = boxA.GetLowerBodyRegion();
        Assert.Equal(100, lower.X);
        Assert.Equal(200, lower.Y);
        Assert.Equal(100, lower.Width);
        Assert.Equal(100, lower.Height);
    }

    [Fact]
    public void BoundingBox_RejectsInvalidDimensions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoundingBox(-1, 0, 10, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoundingBox(0, 0, 0, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoundingBox(0, 0, 10, -5));
    }

    [Fact]
    public async Task InMemoryUnitOfWork_SupportsCoreRepositoryWorkflow()
    {
        var uow = new InMemoryUnitOfWork();

        await uow.StudyAreas.AddAsync(new StudyArea { AreaCode = "MAIN_HALL", Name = "Main Hall", Capacity = 6 });
        await uow.Cameras.AddAsync(new Camera { CameraId = "CAM01", StudyAreaId = 1, Name = "Cam 1" });
        await uow.Seats.AddAsync(TestFixtures.CreateSeat("A1", "CAM01", SeatStatus.Free));
        await uow.OccupancyEvents.AddAsync(new OccupancyEvent
        {
            SeatId = "A1",
            CameraId = "CAM01",
            PreviousStatus = SeatStatus.Free,
            NewStatus = SeatStatus.Occupied,
            RecordedAtUtc = TestFixtures.BaseTimeUtc
        });
        await uow.Alerts.AddAsync(new Alert
        {
            SeatId = "A1",
            CameraId = "CAM01",
            Severity = AlertSeverity.High,
            Status = AlertStatus.Open,
            Description = "Unattended bag"
        });
        await uow.SaveChangesAsync();

        Assert.Equal(1, uow.SaveChangesCalls);
        Assert.Single(await uow.OccupancyEvents.GetRecentBySeatAsync("A1"));
        Assert.Single(await uow.Alerts.GetOpenAlertsAsync());

        await uow.Alerts.UpdateVerificationAsync(1, AlertStatus.Verified, "staff.ali", TestFixtures.BaseTimeUtc.AddMinutes(2), "Secured");
        Assert.Empty(await uow.Alerts.GetOpenAlertsAsync());
    }
}
