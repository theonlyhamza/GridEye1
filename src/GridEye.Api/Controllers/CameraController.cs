using Microsoft.AspNetCore.Mvc;
using GridEye.Api.DTOs;
using GridEye.Api.Services;

namespace GridEye.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class CameraController : ControllerBase
{
    private readonly CameraSnapshotStore _store;

    public CameraController(CameraSnapshotStore store)
    {
        _store = store;
    }

    // =====================================
    // POST: api/camera/ingest
    // Receives observations from Python
    // =====================================

    [HttpPost("ingest")]
    public IActionResult Ingest(CameraFrameDto request)
    {
        if (string.IsNullOrWhiteSpace(request.CameraId))
        {
            return BadRequest(new
            {
                message = "Camera ID is required."
            });
        }

        if (request.FrameNumber < 0)
        {
            return BadRequest(new
            {
                message = "Frame number cannot be negative."
            });
        }

        if (request.Timestamp.Offset != TimeSpan.Zero)
        {
            return BadRequest(new
            {
                message = "Timestamp must be in UTC."
            });
        }

        if (request.People == null)
        {
            return BadRequest(new
            {
                message = "People list cannot be null."
            });
        }

        foreach (var person in request.People)
        {
            if (person == null)
            {
                return BadRequest(new
                {
                    message = "Person detection cannot be null."
                });
            }

            if (person.TrackId < 0)
            {
                return BadRequest(new
                {
                    message = "Tracking ID cannot be negative."
                });
            }

            if (person.Confidence < 0 ||
                person.Confidence > 1)
            {
                return BadRequest(new
                {
                    message = "Invalid confidence score."
                });
            }

            if (person.BoundingBox == null)
            {
                return BadRequest(new
                {
                    message = "Bounding box is required."
                });
            }

            var box = person.BoundingBox;

            if (box.X < 0 || box.Y < 0 ||
                box.Width <= 0 || box.Height <= 0)
            {
                return BadRequest(new
                {
                    message = "Invalid bounding box."
                });
            }
        }

        // Save latest observation
        _store.Update(request);

        return Ok(new
        {
            message = "Camera frame received successfully.",
            cameraId = request.CameraId,
            frameNumber = request.FrameNumber,
            peopleReceived = request.People.Count,
            receivedAt = DateTimeOffset.UtcNow
        });
    }

    // =====================================
    // GET: api/camera/latest
    // Dashboard retrieves latest observation
    // =====================================

    [HttpGet("latest")]
    public IActionResult GetLatest()
    {
        var latestFrame = _store.GetLatest();

        if (latestFrame == null)
        {
            return NotFound(new
            {
                message = "No camera data received yet."
            });
        }

        return Ok(latestFrame);
    }
}