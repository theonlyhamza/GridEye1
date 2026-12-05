using GridEye.Core.Algorithms;
using GridEye.Core.Enums;
using GridEye.Core.Models;
using GridEye.TestSupport;

namespace GridEye.UnitTests;

public class AlertTriageQueueTests
{
    [Fact]
    public void Dequeue_OrdersByHighestSeverityThenOldestTimestamp()
    {
        var t0 = TestFixtures.BaseTimeUtc;
        var queue = new AlertTriageQueue();

        var lowOld = new Alert { AlertId = 1, SeatId = "A1", Severity = AlertSeverity.Low, RecordedAtUtc = t0 };
        var highNew = new Alert { AlertId = 2, SeatId = "A2", Severity = AlertSeverity.High, RecordedAtUtc = t0.AddMinutes(5) };
        var highOld = new Alert { AlertId = 3, SeatId = "A3", Severity = AlertSeverity.High, RecordedAtUtc = t0.AddMinutes(1) };
        var critical = new Alert { AlertId = 4, SeatId = "A4", Severity = AlertSeverity.Critical, RecordedAtUtc = t0.AddMinutes(10) };
        var medium = new Alert { AlertId = 5, SeatId = "A5", Severity = AlertSeverity.Medium, RecordedAtUtc = t0.AddMinutes(2) };

        queue.Enqueue(lowOld);
        queue.Enqueue(highNew);
        queue.Enqueue(highOld);
        queue.Enqueue(critical);
        queue.Enqueue(medium);

        Assert.Equal(5, queue.Count);
        Assert.Equal(4, queue.Peek().AlertId);

        Assert.Equal(4, queue.Dequeue().AlertId); // Critical
        Assert.Equal(3, queue.Dequeue().AlertId); // High (older)
        Assert.Equal(2, queue.Dequeue().AlertId); // High (newer)
        Assert.Equal(5, queue.Dequeue().AlertId); // Medium
        Assert.Equal(1, queue.Dequeue().AlertId); // Low
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void TryEnqueue_PreventsDuplicatePersistedAlertIdsUntilDequeued()
    {
        var queue = new AlertTriageQueue();
        var alert = new Alert { AlertId = 42, SeatId = "A1", Severity = AlertSeverity.High, RecordedAtUtc = TestFixtures.BaseTimeUtc };

        Assert.True(queue.TryEnqueue(alert));
        Assert.False(queue.TryEnqueue(alert));
        Assert.Throws<InvalidOperationException>(() => queue.Enqueue(alert));

        var dequeued = queue.Dequeue();
        Assert.Equal(42, dequeued.AlertId);

        // Once dequeued, the same ID can be re-queued if needed.
        Assert.True(queue.TryEnqueue(alert));
    }

    [Fact]
    public void EmptyQueue_ThrowsOnDequeueAndPeek()
    {
        var queue = new AlertTriageQueue();

        Assert.False(queue.TryPeek(out _));
        Assert.False(queue.TryDequeue(out _));
        Assert.Throws<InvalidOperationException>(() => queue.Peek());
        Assert.Throws<InvalidOperationException>(() => queue.Dequeue());
    }
}
