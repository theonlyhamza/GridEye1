using GridEye.Core.Algorithms;
using GridEye.Core.Enums;
using GridEye.Core.Models;
using GridEye.TestSupport;

namespace GridEye.UnitTests;

public class OccupancyEngineTests
{
    private static OccupancyEngine CreateEngine(
        SeatStatus initialStatus = SeatStatus.Free,
        OccupancyEngineOptions? options = null)
    {
        var manager = TestFixtures.CreateManagerWithDefaultSeats(initialStatus);
        return new OccupancyEngine(manager, options ?? new OccupancyEngineOptions
        {
            OccupiedConfirmDuration = TimeSpan.FromSeconds(5),
            FreeConfirmDuration = TimeSpan.FromSeconds(10),
            ItemsLeftBehindConfirmDuration = TimeSpan.FromSeconds(15),
            LowConfidenceConfirmDuration = TimeSpan.FromSeconds(8),
            CameraLostTimeout = TimeSpan.FromSeconds(20)
        });
    }

    [Fact]
    public void SingleFrameNoise_DoesNotFlipSeatFromFreeToOccupied()
    {
        var t0 = TestFixtures.BaseTimeUtc;
        var manager = TestFixtures.CreateManagerWithDefaultSeats(SeatStatus.Free);
        var engine = new OccupancyEngine(manager);

        // Frame 1: person briefly detected on A1
        var r1 = engine.ProcessObservation(TestFixtures.CreateObservation(
            t0, 1, people: [new ObservedPerson { TrackId = 1, Confidence = 0.92, SeatId = "A1" }]));
        Assert.Empty(r1.Transitions);
        Assert.Equal(SeatStatus.Free, manager.GetAllSeats()["A1"]);

        // Frame 2 (3s later): person gone -> timer must reset
        var r2 = engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(3), 2));
        Assert.Empty(r2.Transitions);

        // Frame 3 (6s after t0): brief glitch again -> should NOT use stale t0 timer!
        var r3 = engine.ProcessObservation(TestFixtures.CreateObservation(
            t0.AddSeconds(6), 3, people: [new ObservedPerson { TrackId = 2, Confidence = 0.91, SeatId = "A1" }]));
        Assert.Empty(r3.Transitions);
        Assert.Equal(SeatStatus.Free, manager.GetAllSeats()["A1"]);
    }

    [Fact]
    public void FreeToOccupied_ConfirmsAfterHysteresisDuration()
    {
        var t0 = TestFixtures.BaseTimeUtc;
        var manager = TestFixtures.CreateManagerWithDefaultSeats(SeatStatus.Free);
        var engine = new OccupancyEngine(manager);
        var person = new ObservedPerson { TrackId = 10, Confidence = 0.95, SeatId = "A1" };

        engine.ProcessObservation(TestFixtures.CreateObservation(t0, 1, people: [person]));
        var beforeThreshold = engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(4), 2, people: [person]));

        Assert.Empty(beforeThreshold.Transitions);
        Assert.Equal(SeatStatus.Free, manager.GetAllSeats()["A1"]);

        var atThreshold = engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(5), 3, people: [person]));

        var evt = Assert.Single(atThreshold.Transitions);
        Assert.Equal("A1", evt.SeatId);
        Assert.Equal(SeatStatus.Free, evt.PreviousStatus);
        Assert.Equal(SeatStatus.Occupied, evt.NewStatus);
        Assert.Equal(SeatStatus.Occupied, manager.GetAllSeats()["A1"]);
        Assert.Equal(1, atThreshold.Counts.Occupied);
        Assert.Equal(2, atThreshold.Counts.Free);
    }

    [Fact]
    public void OccupiedToFree_RequiresTenSecondsWithoutPersonOrBag()
    {
        var t0 = TestFixtures.BaseTimeUtc;
        var manager = TestFixtures.CreateManagerWithDefaultSeats(SeatStatus.Occupied);
        var engine = new OccupancyEngine(manager);

        engine.ProcessObservation(TestFixtures.CreateObservation(t0, 1));
        var at9s = engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(9), 2));
        Assert.Empty(at9s.Transitions);
        Assert.Equal(SeatStatus.Occupied, manager.GetAllSeats()["A1"]);

        var at10s = engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(10), 3));
        Assert.Equal(3, at10s.Transitions.Count);
        Assert.All(at10s.Transitions, t =>
        {
            Assert.Equal(SeatStatus.Occupied, t.PreviousStatus);
            Assert.Equal(SeatStatus.Free, t.NewStatus);
        });
        Assert.Equal(3, at10s.Counts.Free);
    }

    [Fact]
    public void OccupiedToItemsLeftBehind_RaisesAlertWhenBagRemainsWithoutPerson()
    {
        var t0 = TestFixtures.BaseTimeUtc;
        var manager = TestFixtures.CreateManagerWithDefaultSeats(SeatStatus.Occupied);
        var engine = new OccupancyEngine(manager, new OccupancyEngineOptions
        {
            ItemsLeftBehindConfirmDuration = TimeSpan.FromSeconds(15),
            FreeConfirmDuration = TimeSpan.FromSeconds(10)
        });

        var bagOnA2 = new ObservedObject
        {
            ClassName = "backpack",
            Confidence = 0.89,
            SeatId = "A2"
        };

        // Keep A1 and A3 occupied while A2 has only a backpack.
        var people = new[]
        {
            new ObservedPerson { TrackId = 1, Confidence = 0.93, SeatId = "A1" },
            new ObservedPerson { TrackId = 2, Confidence = 0.90, SeatId = "A3" }
        };

        engine.ProcessObservation(TestFixtures.CreateObservation(t0, 1, people: people, objects: [bagOnA2]));
        var at14s = engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(14), 2, people: people, objects: [bagOnA2]));
        Assert.Empty(at14s.Transitions);
        Assert.Empty(at14s.RaisedAlerts);

        var at15s = engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(15), 3, people: people, objects: [bagOnA2]));
        var evt = Assert.Single(at15s.Transitions);
        Assert.Equal("A2", evt.SeatId);
        Assert.Equal(SeatStatus.ItemsLeftBehind, evt.NewStatus);

        var alert = Assert.Single(at15s.RaisedAlerts);
        Assert.Equal("A2", alert.SeatId);
        Assert.Equal(AlertType.PossibleUnattendedItem, alert.AlertType);
        Assert.Equal(AlertSeverity.High, alert.Severity);
        Assert.Equal("backpack", alert.DetectedItemClass);
        Assert.Equal(0.89, alert.Confidence);
    }

    [Fact]
    public void BoundingBoxFallback_AssociatesPersonLowerBodyToMatchingSeat()
    {
        var t0 = TestFixtures.BaseTimeUtc;
        var manager = TestFixtures.CreateManagerWithDefaultSeats(SeatStatus.Free);
        var engine = new OccupancyEngine(manager);

        // Seat A2 is at x=240, y=70, w=160, h=160. Provide person without explicit SeatId.
        var personWithoutSeatId = new ObservedPerson
        {
            TrackId = 7,
            Confidence = 0.94,
            SeatId = null,
            BoundingBox = new BoundingBox(260, 40, 120, 180)
        };

        engine.ProcessObservation(TestFixtures.CreateObservation(t0, 1, people: [personWithoutSeatId]));
        var result = engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(5), 2, people: [personWithoutSeatId]));

        var evt = Assert.Single(result.Transitions);
        Assert.Equal("A2", evt.SeatId);
        Assert.Equal(SeatStatus.Occupied, evt.NewStatus);
    }

    [Fact]
    public void CameraTimeout_ClearsPendingPersonEvidenceEvenWhenSeatIsUnknown()
    {
        var manager = TestFixtures.CreateManagerWithDefaultSeats(SeatStatus.Unknown);
        var engine = new OccupancyEngine(manager);
        var person = new ObservedPerson { Confidence = 0.95, SeatId = "A1" };
        var t0 = TestFixtures.BaseTimeUtc;

        engine.ProcessObservation(TestFixtures.CreateObservation(t0, 1, people: [person]));
        Assert.Empty(engine.EvaluateCameraTimeouts(t0.AddSeconds(16)).Transitions);

        var reconnect = engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(17), 2, people: [person]));
        Assert.Empty(reconnect.Transitions);
        Assert.Equal(SeatStatus.Unknown, manager.GetAllSeats()["A1"]);

        engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(22), 3, people: [person]));
        Assert.Equal(SeatStatus.Occupied, manager.GetAllSeats()["A1"]);
    }

    [Fact]
    public void CameraTimeoutAndLowConfidence_TransitionSeatsToUnknown()
    {
        var t0 = TestFixtures.BaseTimeUtc;
        var manager = TestFixtures.CreateManagerWithDefaultSeats(SeatStatus.Occupied);
        var engine = new OccupancyEngine(manager, new OccupancyEngineOptions
        {
            LowConfidenceConfirmDuration = TimeSpan.FromSeconds(5),
            CameraLostTimeout = TimeSpan.FromSeconds(15),
            MinPersonConfidence = 0.50
        });

        // Sustained low-confidence detections on A1 only
        var weakPerson = new ObservedPerson { TrackId = 1, Confidence = 0.25, SeatId = "A1" };
        var strongA2 = new ObservedPerson { TrackId = 2, Confidence = 0.90, SeatId = "A2" };
        var strongA3 = new ObservedPerson { TrackId = 3, Confidence = 0.90, SeatId = "A3" };

        engine.ProcessObservation(TestFixtures.CreateObservation(t0, 1, people: [weakPerson, strongA2, strongA3]));
        var at5s = engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(5), 2, people: [weakPerson, strongA2, strongA3]));

        var lowConfEvt = Assert.Single(at5s.Transitions);
        Assert.Equal("A1", lowConfEvt.SeatId);
        Assert.Equal(SeatStatus.Unknown, lowConfEvt.NewStatus);

        // Camera goes silent past CameraLostTimeout (15s after t0+5s -> check at t0+21s)
        var timeoutResult = engine.EvaluateCameraTimeouts(t0.AddSeconds(21));
        Assert.Equal(2, timeoutResult.Transitions.Count); // A2 and A3 transition to Unknown; A1 already Unknown
        Assert.Equal(3, timeoutResult.Counts.Unknown);
    }

    [Fact]
    public void StaleFrame_IsIgnoredWithoutChangingState()
    {
        var t0 = TestFixtures.BaseTimeUtc;
        var manager = TestFixtures.CreateManagerWithDefaultSeats(SeatStatus.Free);
        var engine = new OccupancyEngine(manager);

        engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(10), 100));
        var stale = engine.ProcessObservation(TestFixtures.CreateObservation(t0.AddSeconds(5), 50));

        Assert.True(stale.IgnoredAsStale);
        Assert.Empty(stale.Transitions);
    }

    // One observation per second, like the camera service.
    private static (SeatStatus Status, int Alerts) Simulate(
        SeatStatus start, int seconds, Func<int, (double? Person, double? Bag)> frame)
    {
        var manager = TestFixtures.CreateManagerWithDefaultSeats(start);
        var engine = new OccupancyEngine(manager);
        int alerts = 0;
        for (int i = 0; i < seconds; i++)
        {
            var (person, bag) = frame(i);
            var result = engine.ProcessObservation(TestFixtures.CreateObservation(
                TestFixtures.BaseTimeUtc.AddSeconds(i), i,
                people: person is null ? [] : [new ObservedPerson { Confidence = person.Value, SeatId = "A1" }],
                objects: bag is null ? [] : [new ObservedObject { ClassName = "backpack", Confidence = bag.Value, SeatId = "A1" }]));
            alerts += result.RaisedAlerts.Count;
        }
        return (manager.GetAllSeats()["A1"], alerts);
    }

    [Theory]
    [InlineData(SeatStatus.Occupied)]
    [InlineData(SeatStatus.Unknown)]
    [InlineData(SeatStatus.Free)]
    public void UnattendedBag_RaisesOneAlert_FromAnyStartingState(SeatStatus start)
    {
        var (status, alerts) = Simulate(start, 120, _ => (null, 0.8));
        Assert.Equal(SeatStatus.ItemsLeftBehind, status);
        Assert.Equal(1, alerts);
    }

    [Fact]
    public void OccasionalMissedDetection_DoesNotPreventAlert()
    {
        var (status, alerts) = Simulate(SeatStatus.Occupied, 120, i => (null, i % 20 == 19 ? null : 0.8));
        Assert.Equal(SeatStatus.ItemsLeftBehind, status);
        Assert.Equal(1, alerts);
    }

    [Fact]
    public void BagAtPythonThreshold_IsAccepted()
    {
        Assert.Equal(SeatStatus.ItemsLeftBehind, Simulate(SeatStatus.Occupied, 120, _ => (null, 0.37)).Status);
    }

    [Fact]
    public void FlickeringPersonDetection_StillMarksSeatOccupied()
    {
        Assert.Equal(SeatStatus.Occupied, Simulate(SeatStatus.Free, 60, i => (i % 5 == 4 ? null : 0.9, null)).Status);
    }

    [Fact]
    public void RestoredSeats_BecomeUnknown_WhenCameraNeverReconnects()
    {
        var manager = TestFixtures.CreateManagerWithDefaultSeats(SeatStatus.Occupied);
        var engine = new OccupancyEngine(manager);
        engine.TrackCamera("CAM01", TestFixtures.BaseTimeUtc);
        var result = engine.EvaluateCameraTimeouts(TestFixtures.BaseTimeUtc.AddSeconds(16));
        Assert.Equal(3, result.Counts.Unknown);
    }

    [Fact]
    public void Checkpoint_RestoresSeatStateAfterFailedSave()
    {
        var manager = TestFixtures.CreateManagerWithDefaultSeats(SeatStatus.Free);
        var engine = new OccupancyEngine(manager);
        var person = new ObservedPerson { Confidence = 0.9, SeatId = "A1" };
        engine.ProcessObservation(TestFixtures.CreateObservation(TestFixtures.BaseTimeUtc, 1, people: [person]));
        var rollback = engine.CreateCheckpoint("CAM01");
        var next = TestFixtures.CreateObservation(TestFixtures.BaseTimeUtc.AddSeconds(5), 2, people: [person]);
        Assert.Single(engine.ProcessObservation(next).Transitions);

        rollback();

        Assert.Equal(SeatStatus.Free, manager.GetAllSeats()["A1"]);
        Assert.Single(engine.ProcessObservation(next).Transitions); // same frame can be retried
    }
}
