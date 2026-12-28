using GridEye.Api.Controllers;
using GridEye.Api.DTOs;
using GridEye.Api.Services;
using GridEye.Core.Algorithms;
using GridEye.Core.Models;
using GridEye.Core.Seats;
using GridEye.TestSupport;
using Microsoft.Extensions.Configuration;

namespace GridEye.IntegrationTests;

public class OccupancyCoordinatorTests
{
    private readonly SeatManager _seats = new();
    private readonly InMemoryUnitOfWork _uow = new();
    private readonly OccupancyCoordinator _coordinator;

    public OccupancyCoordinatorTests()
    {
        _coordinator = new OccupancyCoordinator(_seats, new OccupancyEngine(_seats),
            new SlidingWindowStats(), new AlertTriageQueue());
    }

    [Fact]
    public async Task GlobalWindow_AcceptsTwoCamerasWithReversedFrameTimestamps()
    {
        var now = DateTimeOffset.UtcNow;
        await _coordinator.ProcessObservationAsync(TestFixtures.CreateObservation(now, 1, "CAM01"), _uow);
        var second = await _coordinator.ProcessObservationAsync(
            TestFixtures.CreateObservation(now.AddMilliseconds(-200), 1, "CAM02"), _uow);

        Assert.False(second.Evaluation.IgnoredAsStale);
        Assert.Equal(2, _coordinator.GetWindowMetrics().SampleCount);
    }

    [Fact]
    public async Task Calibration_SaveFailureRestoresExistingSeatAndDoesNotPublishNewSeat()
    {
        await _uow.Cameras.AddAsync(new Camera { CameraId = "CAM01" });
        await _uow.Seats.AddAsync(TestFixtures.CreateSeat());
        _uow.SaveFailure = new InvalidOperationException("Save failed");
        var request = new SeatCalibrationRequestDto
        {
            CameraId = "CAM01",
            Seats = [new() { SeatId = "A1", RectX = 100, RectWidth = 50, RectHeight = 50 },
                     new() { SeatId = "A2", RectWidth = 50, RectHeight = 50 }]
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => _coordinator.CalibrateSeatsAsync(request, _uow));
        var seat = Assert.Single(_seats.GetSeatsByCamera("CAM01"));
        Assert.Equal("A1", seat.SeatId);
        Assert.Equal(40, seat.RectX);
        Assert.Null(seat.NormX);
    }

    [Fact]
    public async Task Calibration_CannotMoveAnotherCamerasSeat()
    {
        await _uow.Cameras.AddAsync(new Camera { CameraId = "CAM02" });
        await _uow.Seats.AddAsync(TestFixtures.CreateSeat());
        var request = new SeatCalibrationRequestDto
        {
            CameraId = "CAM02",
            Seats = [new() { SeatId = "A1", RectWidth = 50, RectHeight = 50 }]
        };

        await Assert.ThrowsAsync<ArgumentException>(() => _coordinator.CalibrateSeatsAsync(request, _uow));
        Assert.Single(_seats.GetSeatsByCamera("CAM01"));
        Assert.Equal(0, _uow.SaveChangesCalls);
    }

    [Fact]
    public async Task LatestFrames_AreIsolatedAndExcludeStaleAndFailedIngests()
    {
        await _uow.Cameras.AddAsync(new Camera { CameraId = "CAM01" });
        await _uow.Cameras.AddAsync(new Camera { CameraId = "CAM02" });
        var store = new CameraSnapshotStore();
        var controller = new CameraController(store, new FrameValidator(new ConfigurationBuilder().Build()),
            _coordinator, _uow);
        var now = DateTimeOffset.UtcNow;
        var first = new CameraFrameDto { CameraId = "CAM01", Timestamp = now, FrameNumber = 2 };
        var second = new CameraFrameDto { CameraId = "CAM02", Timestamp = now.AddSeconds(-1), FrameNumber = 1 };
        await controller.Ingest(first, default);
        await controller.Ingest(second, default);
        await controller.Ingest(new CameraFrameDto { CameraId = "CAM01", Timestamp = now, FrameNumber = 1 }, default);
        _uow.SaveFailure = new InvalidOperationException("Save failed");
        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.Ingest(
            new CameraFrameDto { CameraId = "CAM01", Timestamp = now, FrameNumber = 3 }, default));

        Assert.Same(first, store.GetLatest("cam01"));
        Assert.Same(second, store.GetLatest("CAM02"));
        Assert.Same(second, store.GetLatest());
        Assert.Null(store.GetLatest("CAM03"));
    }
}
