using GridEye.Core.Models;

namespace GridEye.Core.Algorithms;

/// <summary>
/// Aggregated occupancy metrics for a single UTC hour bucket (0..23).
/// </summary>
public sealed record HourlyUsageMetric(
    int HourOfDay,
    double AvgOccupied,
    double AvgUtilizationPct,
    int SampleCount);

/// <summary>
/// Computes top-k busiest (peak) and quietest hours using bounded heaps in O(h log k) time.
/// </summary>
public static class UsageAnalytics
{
    private readonly record struct PeakMinKey(double AvgUtilizationPct, double AvgOccupied, int HourOfDay)
        : IComparable<PeakMinKey>
    {
        public int CompareTo(PeakMinKey other)
        {
            int util = AvgUtilizationPct.CompareTo(other.AvgUtilizationPct);
            if (util != 0) return util;

            int occ = AvgOccupied.CompareTo(other.AvgOccupied);
            if (occ != 0) return occ;

            // Prefer lower hour numbers on exact ties (higher hour evicted first).
            return other.HourOfDay.CompareTo(HourOfDay);
        }
    }

    private readonly record struct QuietMaxKey(double AvgUtilizationPct, double AvgOccupied, int HourOfDay)
        : IComparable<QuietMaxKey>
    {
        public int CompareTo(QuietMaxKey other)
        {
            // Max-heap: largest utilization sits at root so it is evicted when heap size > k.
            int util = other.AvgUtilizationPct.CompareTo(AvgUtilizationPct);
            if (util != 0) return util;

            int occ = other.AvgOccupied.CompareTo(AvgOccupied);
            if (occ != 0) return occ;

            return other.HourOfDay.CompareTo(HourOfDay);
        }
    }

    /// <summary>
    /// Aggregates raw <see cref="OccupancySnapshot"/> records into per-hour buckets (0..23 UTC).
    /// </summary>
    public static IReadOnlyList<HourlyUsageMetric> AggregateSnapshotsByHour(
        IEnumerable<OccupancySnapshot> snapshots, TimeZoneInfo? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        var buckets = new Dictionary<int, (double OccupiedSum, double UtilSum, int Count)>();

        foreach (var snapshot in snapshots)
        {
            if (snapshot is null) continue;

            int hour = TimeZoneInfo.ConvertTime(snapshot.RecordedAtUtc, timeZone ?? TimeZoneInfo.Utc).Hour;
            double utilization = snapshot.TotalSeats > 0
                ? (double)snapshot.OccupiedCount / snapshot.TotalSeats * 100.0
                : 0.0;

            if (buckets.TryGetValue(hour, out var agg))
            {
                buckets[hour] = (agg.OccupiedSum + snapshot.OccupiedCount, agg.UtilSum + utilization, agg.Count + 1);
            }
            else
            {
                buckets[hour] = (snapshot.OccupiedCount, utilization, 1);
            }
        }

        return buckets
            .OrderBy(kvp => kvp.Key)
            .Select(kvp => new HourlyUsageMetric(
                kvp.Key,
                kvp.Value.OccupiedSum / kvp.Value.Count,
                kvp.Value.UtilSum / kvp.Value.Count,
                kvp.Value.Count))
            .ToList();
    }

    /// <summary>
    /// Returns the top <paramref name="k"/> busiest hours ordered from highest to lowest utilization
    /// using a bounded min-heap of size k in O(h log k) time.
    /// </summary>
    public static IReadOnlyList<HourlyUsageMetric> GetPeakHours(IEnumerable<HourlyUsageMetric> hourlyMetrics, int k)
    {
        ArgumentNullException.ThrowIfNull(hourlyMetrics);
        if (k <= 0)
            throw new ArgumentOutOfRangeException(nameof(k), "k must be at least 1.");

        var minHeap = new PriorityQueue<HourlyUsageMetric, PeakMinKey>(k + 1);

        foreach (var metric in hourlyMetrics)
        {
            if (metric is null || metric.SampleCount <= 0)
                continue;

            minHeap.Enqueue(metric, new PeakMinKey(metric.AvgUtilizationPct, metric.AvgOccupied, metric.HourOfDay));

            if (minHeap.Count > k)
            {
                minHeap.Dequeue();
            }
        }

        var result = new HourlyUsageMetric[minHeap.Count];
        for (int i = result.Length - 1; i >= 0; i--)
        {
            result[i] = minHeap.Dequeue();
        }

        return result;
    }

    /// <summary>
    /// Returns the top <paramref name="k"/> quietest hours ordered from lowest to highest utilization
    /// using a bounded max-heap of size k in O(h log k) time.
    /// </summary>
    public static IReadOnlyList<HourlyUsageMetric> GetQuietHours(IEnumerable<HourlyUsageMetric> hourlyMetrics, int k)
    {
        ArgumentNullException.ThrowIfNull(hourlyMetrics);
        if (k <= 0)
            throw new ArgumentOutOfRangeException(nameof(k), "k must be at least 1.");

        var maxHeap = new PriorityQueue<HourlyUsageMetric, QuietMaxKey>(k + 1);

        foreach (var metric in hourlyMetrics)
        {
            if (metric is null || metric.SampleCount <= 0)
                continue;

            maxHeap.Enqueue(metric, new QuietMaxKey(metric.AvgUtilizationPct, metric.AvgOccupied, metric.HourOfDay));

            if (maxHeap.Count > k)
            {
                maxHeap.Dequeue();
            }
        }

        var result = new HourlyUsageMetric[maxHeap.Count];
        for (int i = result.Length - 1; i >= 0; i--)
        {
            result[i] = maxHeap.Dequeue();
        }

        return result;
    }
}
