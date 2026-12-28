using GridEye.Api.Services;
using GridEye.Core.Algorithms;
using GridEye.Core.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace GridEye.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AnalyticsController : ControllerBase
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly OccupancyCoordinator _coordinator;

    private readonly TimeZoneInfo _timeZone;

    public AnalyticsController(IUnitOfWork unitOfWork, OccupancyCoordinator coordinator, IConfiguration configuration)
    {
        var zoneId = configuration["Analytics:TimeZone"];
        _timeZone = string.IsNullOrWhiteSpace(zoneId) ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        _unitOfWork = unitOfWork;
        _coordinator = coordinator;
    }

    [HttpGet("peak-hours")]
    public async Task<IActionResult> GetPeakHours(
        [FromQuery] int days = 7,
        [FromQuery] int topK = 3,
        [FromQuery] int? studyAreaId = null,
        CancellationToken cancellationToken = default)
    {
        int clampedDays = Math.Clamp(days, 1, 90);
        int clampedK = Math.Clamp(topK, 1, 24);
        var end = DateTimeOffset.UtcNow;
        var start = end.AddDays(-clampedDays);

        var snapshots = await _unitOfWork.OccupancySnapshots.GetByDateRangeAsync(start, end, studyAreaId, cancellationToken);
        var hourly = UsageAnalytics.AggregateSnapshotsByHour(snapshots, _timeZone);

        return Ok(new
        {
            days = clampedDays,
            topK = clampedK,
            peakHours = UsageAnalytics.GetPeakHours(hourly, clampedK),
            quietHours = UsageAnalytics.GetQuietHours(hourly, clampedK),
            hourlyBreakdown = hourly
        });
    }

    [HttpGet("daily")]
    public async Task<IActionResult> GetDailyUsage(
        [FromQuery] int days = 7,
        [FromQuery] int? studyAreaId = null,
        CancellationToken cancellationToken = default)
    {
        int clampedDays = Math.Clamp(days, 1, 90);
        var end = DateTimeOffset.UtcNow;
        var start = end.AddDays(-clampedDays);

        var snapshots = await _unitOfWork.OccupancySnapshots.GetByDateRangeAsync(start, end, studyAreaId, cancellationToken);
        var daily = snapshots
            .GroupBy(s => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.RecordedAtUtc, _timeZone).DateTime))
            .OrderBy(g => g.Key)
            .Select(g => new
            {
                date = g.Key.ToString("yyyy-MM-dd"),
                snapshotCount = g.Count(),
                avgOccupied = Math.Round(g.Average(s => s.OccupiedCount), 2),
                peakOccupied = g.Max(s => s.OccupiedCount),
                avgFree = Math.Round(g.Average(s => s.FreeCount), 2),
                avgUtilizationPct = Math.Round(g.Average(s => s.TotalSeats > 0 ? (double)s.OccupiedCount / s.TotalSeats * 100.0 : 0.0), 2)
            })
            .ToList();

        return Ok(daily);
    }

    [HttpGet("window")]
    public IActionResult GetSlidingWindow()
    {
        var (sampleCount, avgOccupied, maxOccupied, windowSeconds) = _coordinator.GetWindowMetrics();
        return Ok(new
        {
            windowSeconds,
            sampleCount,
            averageOccupied = avgOccupied,
            maxOccupied
        });
    }
}
