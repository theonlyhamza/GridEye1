
using Microsoft.AspNetCore.Mvc;
using GridEye.Api.DTOs;

namespace GridEye.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class CameraController : ControllerBase
{
    [HttpPost("ingest")]
    public IActionResult Ingest(CameraFrameDto request)
    {
        // Validate camera ID
        if (string.IsNullOrWhiteSpace(request.CameraId))
        {
            return BadRequest(new
            {
                message = "Camera ID is required."
            });
        }

        // Validate frame number
        if (request.FrameNumber < 0)
        {
            return BadRequest(new
            {
                message = "Frame number cannot be negative."
            });
        }

        // Require a UTC timestamp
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

        // Validate each detected person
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

            if (person.Confidence < 0 || person.Confidence > 1)
            {
                return BadRequest(new
                {
                    message = "Confidence must be between 0 and 1."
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
                    message = "Invalid bounding box coordinates."
                });
            }
        }

        // Return successful response
        return Ok(new
        {
            message = "Camera frame received successfully.",
            cameraId = request.CameraId,
            frameNumber = request.FrameNumber,
            peopleReceived = request.People.Count,
            receivedAt = DateTimeOffset.UtcNow
        });
    }
}
