using GridEye.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GridEye.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class HealthController : ControllerBase
{
    private readonly GridEyeDbContext _dbContext;

    public HealthController(GridEyeDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        bool dbConnected;
        try
        {
            dbConnected = await _dbContext.Database.CanConnectAsync(cancellationToken);
        }
        catch
        {
            dbConnected = false;
        }

        if (!dbConnected)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                status = "Unhealthy",
                database = "Unavailable",
                checkedAtUtc = DateTimeOffset.UtcNow
            });
        }

        var cameras = await _dbContext.Cameras
            .AsNoTracking()
            .OrderBy(c => c.CameraId)
            .Select(c => new
            {
                cameraId = c.CameraId,
                studyAreaId = c.StudyAreaId,
                name = c.Name,
                frameWidth = c.FrameWidth,
                frameHeight = c.FrameHeight,
                status = c.Status,
                lastHeartbeatUtc = c.LastHeartbeatUtc
            })
            .ToListAsync(cancellationToken);

        return Ok(new
        {
            status = "Healthy",
            database = "Connected",
            checkedAtUtc = DateTimeOffset.UtcNow,
            cameras
        });
    }
}
