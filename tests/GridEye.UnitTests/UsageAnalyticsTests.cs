using GridEye.Core.Algorithms;
using GridEye.Core.Models;
using GridEye.TestSupport;

namespace GridEye.UnitTests;

public class UsageAnalyticsTests
{
    [Fact]
    public void GetPeakAndQuietHours_ReturnsTopKInExpectedOrder()
    {
        var hourly = new[]
        {
            new HourlyUsageMetric(8, 1.0, 16.67, 10),
            new HourlyUsageMetric(9, 2.0, 33.33, 10),
            new HourlyUsageMetric(12, 5.5, 91.67, 10),
            new HourlyUsageMetric(13, 6.0, 100.00, 10),
            new HourlyUsageMetric(14, 5.0, 83.33, 10),
            new HourlyUsageMetric(21, 0.5, 8.33, 10)
        };

        var peaks = UsageAnalytics.GetPeakHours(hourly, 3);
        Assert.Equal(new[] { 13, 12, 14 }, peaks.Select(p => p.HourOfDay).ToArray());

        var quiet = UsageAnalytics.GetQuietHours(hourly, 3);
        Assert.Equal(new[] { 21, 8, 9 }, quiet.Select(q => q.HourOfDay).ToArray());
    }

    [Fact]
    public void GetPeakHours_HandlesKLargerThanInputAndSkipsZeroSampleBuckets()
    {
        var hourly = new[]
        {
            new HourlyUsageMetric(10, 3.0, 50.0, 5),
            new HourlyUsageMetric(11, 0.0, 0.0, 0),
            new HourlyUsageMetric(15, 4.5, 75.0, 5)
        };

        var peaks = UsageAnalytics.GetPeakHours(hourly, 5);
        Assert.Equal(2, peaks.Count);
        Assert.Equal(15, peaks[0].HourOfDay);
        Assert.Equal(10, peaks[1].HourOfDay);
    }

    [Fact]
    public void AggregateSnapshotsByHour_ComputesHourlyAverages()
    {
        var day = TestFixtures.BaseTimeUtc.Date;
        var snapshots = new[]
        {
            new OccupancySnapshot { TotalSeats = 6, OccupiedCount = 2, RecordedAtUtc = new DateTimeOffset(day.AddHours(9), TimeSpan.Zero) },
            new OccupancySnapshot { TotalSeats = 6, OccupiedCount = 4, RecordedAtUtc = new DateTimeOffset(day.AddHours(9).AddMinutes(30), TimeSpan.Zero) },
            new OccupancySnapshot { TotalSeats = 6, OccupiedCount = 6, RecordedAtUtc = new DateTimeOffset(day.AddHours(13), TimeSpan.Zero) }
        };

        var aggregated = UsageAnalytics.AggregateSnapshotsByHour(snapshots);

        Assert.Equal(2, aggregated.Count);
        Assert.Equal(9, aggregated[0].HourOfDay);
        Assert.Equal(3.0, aggregated[0].AvgOccupied, precision: 6);
        Assert.Equal(50.0, aggregated[0].AvgUtilizationPct, precision: 6);
        Assert.Equal(2, aggregated[0].SampleCount);

        Assert.Equal(13, aggregated[1].HourOfDay);
        Assert.Equal(100.0, aggregated[1].AvgUtilizationPct, precision: 6);
    }

    [Fact]
    public void GetPeakAndQuietHours_RejectsNonPositiveK()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UsageAnalytics.GetPeakHours(Array.Empty<HourlyUsageMetric>(), 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => UsageAnalytics.GetQuietHours(Array.Empty<HourlyUsageMetric>(), -2));
    }
}
