using GridEye.Core.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace GridEye.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class HistoryController : ControllerBase
{
    private readonly IUnitOfWork _unitOfWork;

    public HistoryController(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    [HttpGet("events")]
    public async Task<IActionResult> GetEvents(
        [FromQuery] string? seatId = null,
        [FromQuery] string? cameraId = null,
        [FromQuery] DateTimeOffset? fromUtc = null,
        [FromQuery] DateTimeOffset? toUtc = null,
        [FromQuery] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(seatId))
        {
            var seatEvents = await _unitOfWork.OccupancyEvents.GetRecentBySeatAsync(seatId, limit, cancellationToken);
            return Ok(seatEvents);
        }

        var end = toUtc ?? DateTimeOffset.UtcNow;
        var start = fromUtc ?? end.AddDays(-7);

        if (start > end)
            return BadRequest(new ProblemDetails { Status = 400, Title = "Bad Request", Detail = "fromUtc cannot be after toUtc." });

        var events = await _unitOfWork.OccupancyEvents.GetByDateRangeAsync(start, end, cameraId, cancellationToken);
        return Ok(events.Take(Math.Clamp(limit, 1, 500)));
    }

    [HttpGet("snapshots")]
    public async Task<IActionResult> GetSnapshots(
        [FromQuery] int? studyAreaId = null,
        [FromQuery] DateTimeOffset? fromUtc = null,
        [FromQuery] DateTimeOffset? toUtc = null,
        CancellationToken cancellationToken = default)
    {
        var end = toUtc ?? DateTimeOffset.UtcNow;
        var start = fromUtc ?? end.AddDays(-7);

        if (start > end)
            return BadRequest(new ProblemDetails { Status = 400, Title = "Bad Request", Detail = "fromUtc cannot be after toUtc." });

        var snapshots = await _unitOfWork.OccupancySnapshots.GetByDateRangeAsync(start, end, studyAreaId, cancellationToken);
        return Ok(snapshots);
    }
}
