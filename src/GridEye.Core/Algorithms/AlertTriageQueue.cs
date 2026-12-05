using GridEye.Core.Models;

namespace GridEye.Core.Algorithms;

/// <summary>
/// Binary heap priority queue ordering staff alerts by highest severity first,
/// breaking ties by oldest timestamp first (O(log n) enqueue/dequeue, O(1) peek).
/// </summary>
public sealed class AlertTriageQueue
{
    private readonly record struct AlertPriorityKey(byte SeverityScore, DateTimeOffset RecordedAtUtc, long SequenceId)
        : IComparable<AlertPriorityKey>
    {
        public int CompareTo(AlertPriorityKey other)
        {
            // Higher severity score has higher priority (comes first).
            int severityComparison = other.SeverityScore.CompareTo(SeverityScore);
            if (severityComparison != 0)
                return severityComparison;

            // Older alert has higher priority (comes first).
            int timeComparison = RecordedAtUtc.CompareTo(other.RecordedAtUtc);
            if (timeComparison != 0)
                return timeComparison;

            return SequenceId.CompareTo(other.SequenceId);
        }
    }

    private readonly PriorityQueue<Alert, AlertPriorityKey> _heap = new();
    private readonly HashSet<long> _queuedPersistedIds = new();
    private long _sequence;

    public int Count => _heap.Count;

    /// <summary>
    /// Adds an alert to the triage heap in O(log n) time.
    /// Returns false if a persisted alert with the same positive <see cref="Alert.AlertId"/> is already queued.
    /// </summary>
    public bool TryEnqueue(Alert alert)
    {
        ArgumentNullException.ThrowIfNull(alert);

        if (alert.AlertId > 0 && !_queuedPersistedIds.Add(alert.AlertId))
            return false;

        var key = new AlertPriorityKey(alert.SeverityScore, alert.RecordedAtUtc, ++_sequence);
        _heap.Enqueue(alert, key);
        return true;
    }

    /// <summary>
    /// Adds an alert to the triage heap in O(log n) time.
    /// </summary>
    public void Enqueue(Alert alert)
    {
        if (!TryEnqueue(alert))
            throw new InvalidOperationException($"Alert {alert.AlertId} is already in the triage queue.");
    }

    /// <summary>
    /// Removes and returns the highest-priority alert in O(log n) time.
    /// </summary>
    public Alert Dequeue()
    {
        if (!TryDequeue(out var alert))
            throw new InvalidOperationException("The alert triage queue is empty.");

        return alert!;
    }

    /// <summary>
    /// Attempts to remove and return the highest-priority alert in O(log n) time.
    /// </summary>
    public bool TryDequeue(out Alert? alert)
    {
        if (!_heap.TryDequeue(out alert, out _))
            return false;

        if (alert.AlertId > 0)
            _queuedPersistedIds.Remove(alert.AlertId);

        return true;
    }

    /// <summary>
    /// Returns the highest-priority alert without removing it in O(1) time.
    /// </summary>
    public bool TryPeek(out Alert? alert) => _heap.TryPeek(out alert, out _);

    public Alert Peek()
    {
        if (!TryPeek(out var alert))
            throw new InvalidOperationException("The alert triage queue is empty.");

        return alert!;
    }

    public void Clear()
    {
        _heap.Clear();
        _queuedPersistedIds.Clear();
        _sequence = 0;
    }
}
