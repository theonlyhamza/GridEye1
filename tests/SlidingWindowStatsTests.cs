using GridEye.Core.Algorithms;
using GridEye.TestSupport;

namespace GridEye.UnitTests;

public class SlidingWindowStatsTests
{
    [Fact]
    public void EmptyWindow_ReturnsZeroAverageAndMax()
    {
        var stats = new SlidingWindowStats(TimeSpan.FromMinutes(5));

        Assert.Equal(0, stats.Count);
        Assert.Equal(0.0, stats.CurrentAverage);
        Assert.Equal(0, stats.CurrentMax);
    }

    [Fact]
    public void Record_MaintainsRollingAverageAndMonotonicMaxWithinWindow()
    {
        var t0 = TestFixtures.BaseTimeUtc;
        var stats = new SlidingWindowStats(TimeSpan.FromMinutes(5));

        stats.Record(t0, 2);
        stats.Record(t0.AddMinutes(1), 6);
        stats.Record(t0.AddMinutes(2), 4);
        stats.Record(t0.AddMinutes(3), 4);

        Assert.Equal(4, stats.Count);
        Assert.Equal(4.0, stats.CurrentAverage, precision: 6);
        Assert.Equal(6, stats.CurrentMax);

        // At t0 + 6m1s, samples at t0 (2) and t0+1m (6) expire; remaining: [4, 4].
        stats.Record(t0.AddMinutes(6).AddSeconds(1), 1);

        Assert.Equal(3, stats.Count);
        Assert.Equal(3.0, stats.CurrentAverage, precision: 6);
        Assert.Equal(4, stats.CurrentMax);
    }

    [Fact]
    public void Record_HandlesDuplicateMaxValuesAndExactCutoffBoundary()
    {
        var t0 = TestFixtures.BaseTimeUtc;
        var stats = new SlidingWindowStats(TimeSpan.FromMinutes(5));

        stats.Record(t0, 5);
        stats.Record(t0.AddMinutes(2), 5);
        stats.Record(t0.AddMinutes(5), 3); // t0 is exactly at cutoff (t0 + 5m - 5m == t0), so it remains.

        Assert.Equal(3, stats.Count);
        Assert.Equal(5, stats.CurrentMax);

        // Advance 1 second so t0 expires, while t0+2m (5) stays.
        stats.Prune(t0.AddMinutes(5).AddSeconds(1));
        Assert.Equal(2, stats.Count);
        Assert.Equal(5, stats.CurrentMax);

        // Advance past all samples.
        stats.Prune(t0.AddMinutes(15));
        Assert.Equal(0, stats.Count);
        Assert.Equal(0.0, stats.CurrentAverage);
        Assert.Equal(0, stats.CurrentMax);
    }

    [Fact]
    public void Record_RejectsNegativeCountAndOutOfOrderTimestamps()
    {
        var t0 = TestFixtures.BaseTimeUtc;
        var stats = new SlidingWindowStats(TimeSpan.FromMinutes(5));

        Assert.Throws<ArgumentOutOfRangeException>(() => stats.Record(t0, -1));

        stats.Record(t0, 3);
        Assert.Throws<ArgumentOutOfRangeException>(() => stats.Record(t0.AddSeconds(-1), 2));
    }
}
