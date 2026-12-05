using GridEye.Core.Enums;
using GridEye.Core.Seats;
using GridEye.TestSupport;

namespace GridEye.UnitTests;

public class SeatManagerTests
{
    [Fact]
    public void AddSeat_TracksMaintainedCountersInO1()
    {
        var manager = new SeatManager();

        Assert.True(manager.AddSeat("A1"));
        Assert.True(manager.AddSeat(TestFixtures.CreateSeat("A2", initialStatus: SeatStatus.Free)));
        Assert.True(manager.AddSeat(TestFixtures.CreateSeat("A3", initialStatus: SeatStatus.Occupied)));
        Assert.True(manager.AddSeat(TestFixtures.CreateSeat("A4", initialStatus: SeatStatus.ItemsLeftBehind)));

        // Duplicate seat IDs (case-insensitive) should be rejected cleanly.
        Assert.False(manager.AddSeat("a1"));

        var counts = manager.GetCounts();
        Assert.Equal(4, counts.Total);
        Assert.Equal(1, counts.Unknown);
        Assert.Equal(1, counts.Free);
        Assert.Equal(1, counts.Occupied);
        Assert.Equal(1, counts.ItemsLeftBehind);
    }

    [Fact]
    public void UpdateStatus_UpdatesLookupAndMaintainedCounters()
    {
        var manager = TestFixtures.CreateManagerWithDefaultSeats(SeatStatus.Free);

        Assert.Equal(3, manager.CountByStatus(SeatStatus.Free));
        Assert.Equal(0, manager.CountByStatus(SeatStatus.Occupied));

        Assert.True(manager.UpdateStatus("A1", SeatStatus.Occupied));
        Assert.True(manager.UpdateStatus("a2", SeatStatus.ItemsLeftBehind));
        Assert.False(manager.UpdateStatus("MISSING", SeatStatus.Occupied));

        Assert.Equal(1, manager.CountByStatus(SeatStatus.Free));
        Assert.Equal(1, manager.CountByStatus(SeatStatus.Occupied));
        Assert.Equal(1, manager.CountByStatus(SeatStatus.ItemsLeftBehind));

        Assert.True(manager.TryGetSeat("A1", out var seatA1));
        Assert.NotNull(seatA1);
        Assert.Equal(SeatStatus.Occupied, seatA1!.CurrentStatus);
    }

    [Fact]
    public void RemoveSeat_DecrementsCountersAndRemovesLookup()
    {
        var manager = TestFixtures.CreateManagerWithDefaultSeats(SeatStatus.Occupied);

        Assert.True(manager.ContainsSeat("A2"));
        Assert.True(manager.RemoveSeat("A2"));
        Assert.False(manager.RemoveSeat("A2"));
        Assert.False(manager.ContainsSeat("A2"));

        Assert.Equal(2, manager.TotalCount);
        Assert.Equal(2, manager.CountByStatus(SeatStatus.Occupied));
    }

    [Fact]
    public void AddSeat_ThrowsOnBlankSeatId()
    {
        var manager = new SeatManager();
        Assert.Throws<ArgumentException>(() => manager.AddSeat("   "));
    }
}
