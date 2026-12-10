namespace GridEye.Core.Algorithms;

/// <summary>
/// Maintains rolling average and rolling maximum occupancy over a sliding time window
/// using a FIFO queue and a monotonic decreasing deque in O(1) amortized time per sample.
/// </summary>
public sealed class SlidingWindowStats
{
    private readonly record struct Sample(long SequenceId, DateTimeOffset TimestampUtc, int Value);

    private readonly Queue<Sample> _window = new();
    private readonly LinkedList<Sample> _maxDeque = new();
    private long _runningSum;
    private long _nextSequenceId;
    private DateTimeOffset? _lastTimestampUtc;

    public TimeSpan WindowDuration { get; }

    public SlidingWindowStats(TimeSpan? windowDuration = null)
    {
        var duration = windowDuration ?? TimeSpan.FromMinutes(5);
        if (duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(windowDuration), "Window duration must be positive.");

        WindowDuration = duration;
    }

    public int Count => _window.Count;

    public double CurrentAverage => _window.Count == 0 ? 0.0 : (double)_runningSum / _window.Count;

    public int CurrentMax => _maxDeque.Count == 0 ? 0 : _maxDeque.First!.Value.Value;

    /// <summary>
    /// Records an occupancy count sample at <paramref name="timestampUtc"/>,
    /// evicts expired samples, and updates rolling average and max in O(1) amortized time.
    /// </summary>
    public void Record(DateTimeOffset timestampUtc, int occupiedCount)
    {
        if (occupiedCount < 0)
            throw new ArgumentOutOfRangeException(nameof(occupiedCount), "Occupied count cannot be negative.");

        if (_lastTimestampUtc.HasValue && timestampUtc < _lastTimestampUtc.Value)
            throw new ArgumentOutOfRangeException(nameof(timestampUtc), "Samples must be recorded in non-decreasing timestamp order.");

        _lastTimestampUtc = timestampUtc;
        EvictExpired(timestampUtc);

        var sample = new Sample(++_nextSequenceId, timestampUtc, occupiedCount);
        _window.Enqueue(sample);
        _runningSum += occupiedCount;

        // Maintain monotonic decreasing values in deque for O(1) max lookup.
        while (_maxDeque.Count > 0 && _maxDeque.Last!.Value.Value <= occupiedCount)
        {
            _maxDeque.RemoveLast();
        }

        _maxDeque.AddLast(sample);
    }

    /// <summary>
    /// Evicts samples older than (<paramref name="currentUtc"/> - <see cref="WindowDuration"/>)
    /// without inserting a new observation.
    /// </summary>
    public void Prune(DateTimeOffset currentUtc)
    {
        if (_lastTimestampUtc.HasValue && currentUtc < _lastTimestampUtc.Value)
            throw new ArgumentOutOfRangeException(nameof(currentUtc), "Prune timestamp cannot precede the latest sample.");

        EvictExpired(currentUtc);
    }

    public void Clear()
    {
        _window.Clear();
        _maxDeque.Clear();
        _runningSum = 0;
        _nextSequenceId = 0;
        _lastTimestampUtc = null;
    }

    private void EvictExpired(DateTimeOffset referenceUtc)
    {
        var cutoffUtc = referenceUtc - WindowDuration;

        while (_window.Count > 0 && _window.Peek().TimestampUtc < cutoffUtc)
        {
            var expired = _window.Dequeue();
            _runningSum -= expired.Value;

            if (_maxDeque.Count > 0 && _maxDeque.First!.Value.SequenceId == expired.SequenceId)
            {
                _maxDeque.RemoveFirst();
            }
        }
    }
}
