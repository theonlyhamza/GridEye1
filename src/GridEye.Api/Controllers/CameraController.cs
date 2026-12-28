using GridEye.Api.DTOs;
using GridEye.Api.Services;
using GridEye.Core.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace GridEye.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class CameraController : ControllerBase
{
    private readonly CameraSnapshotStore _store;
    private readonly FrameValidator _validator;
    private readonly OccupancyCoordinator _coordinator;
    private readonly IUnitOfWork _unitOfWork;

    public CameraController(
        CameraSnapshotStore store,
        FrameValidator validator,
        OccupancyCoordinator coordinator,
        IUnitOfWork unitOfWork)
    {
        _store = store;
        _validator = validator;
        _coordinator = coordinator;
        _unitOfWork = unitOfWork;
    }

    /// <summary>
    /// Receives versioned JSON frame detections from the Python ML service.
    /// </summary>
    [HttpPost("ingest")]
    [EnableRateLimiting("ingestion")]
    public async Task<IActionResult> Ingest([FromBody] CameraFrameDto? request, CancellationToken cancellationToken)
    {
        var validation = await _validator.ValidateAsync(request, _unitOfWork, cancellationToken);
        if (!validation.IsValid)
        {
            return StatusCode(validation.StatusCode, new ProblemDetails
            {
                Status = validation.StatusCode,
                Title = validation.StatusCode == StatusCodes.Status404NotFound ? "Not Found" : "Bad Request",
                Detail = validation.ErrorMessage,
                Instance = HttpContext.Request.Path
            });
        }

        var outcome = await _coordinator.ProcessObservationAsync(validation.Observation!, _unitOfWork, cancellationToken);
        if (!outcome.Evaluation.IgnoredAsStale)
            _store.Update(request!);

        return Ok(new
        {
            message = outcome.Evaluation.IgnoredAsStale
                ? "Stale frame ignored."
                : "Camera frame received successfully.",
            cameraId = request!.CameraId,
            frameNumber = request.FrameNumber,
            peopleReceived = request.People.Count,
            objectsReceived = request.Objects.Count,
            ignoredAsStale = outcome.Evaluation.IgnoredAsStale,
            transitionsCommitted = outcome.Evaluation.Transitions.Count,
            alertsRaised = outcome.PersistedAlerts.Count,
            counts = outcome.Evaluation.Counts,
            receivedAt = DateTimeOffset.UtcNow
        });
    }

    /// <summary>
    /// Lists registered cameras and active study areas for the dashboard selector.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetCameras(CancellationToken cancellationToken)
    {
        var cameras = await _unitOfWork.Cameras.GetAllAsync(cancellationToken);
        var studyAreas = await _unitOfWork.StudyAreas.GetAllActiveAsync(cancellationToken);
        return Ok(new { studyAreas, cameras });
    }

    /// <summary>
    /// Retrieves the latest raw camera frame payload for live dashboard overlay.
    /// </summary>
    [HttpGet("latest")]
    public IActionResult GetLatest([FromQuery] string? cameraId = null)
    {
        var latestFrame = _store.GetLatest(cameraId);

        if (latestFrame is null)
        {
            return NotFound(new
            {
                message = "No camera data received yet."
            });
        }

        return Ok(latestFrame);
    }
}
