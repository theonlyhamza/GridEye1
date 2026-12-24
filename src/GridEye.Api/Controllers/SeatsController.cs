using GridEye.Api.DTOs;
using GridEye.Api.Services;
using GridEye.Core.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace GridEye.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class SeatsController : ControllerBase
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly OccupancyCoordinator _coordinator;

    public SeatsController(IUnitOfWork unitOfWork, OccupancyCoordinator coordinator)
    {
        _unitOfWork = unitOfWork;
        _coordinator = coordinator;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
    {
        await _coordinator.EnsureInitializedAsync(_unitOfWork, cancellationToken);
        var seats = await _unitOfWork.Seats.GetAllActiveAsync(cancellationToken);

        return Ok(new
        {
            counts = _coordinator.GetLiveCounts(),
            seats
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(string id, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id))
            return BadRequest(new ProblemDetails { Status = 400, Title = "Bad Request", Detail = "Seat ID is required." });

        await _coordinator.EnsureInitializedAsync(_unitOfWork, cancellationToken);
        var seat = await _unitOfWork.Seats.GetByIdAsync(id, cancellationToken);
        if (seat is null)
            return NotFound(new ProblemDetails { Status = 404, Title = "Not Found", Detail = $"Seat '{id}' was not found." });

        return Ok(seat);
    }

    [HttpPut("calibrate")]
    public async Task<IActionResult> Calibrate([FromBody] SeatCalibrationRequestDto? request, CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.CameraId))
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = "CameraId and at least one calibrated seat are required."
            });
        }

        if (request.Seats is null || request.Seats.Count == 0)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = "At least one seat rectangle is required."
            });
        }

        foreach (var seat in request.Seats)
        {
            if (seat is null || string.IsNullOrWhiteSpace(seat.SeatId) ||
                seat.RectX < 0 || seat.RectY < 0 || seat.RectWidth <= 0 || seat.RectHeight <= 0)
            {
                return BadRequest(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Bad Request",
                    Detail = "Each seat must have a non-empty SeatId and valid positive rectangle dimensions."
                });
            }
        }

        var (cameraFound, updatedSeats) = await _coordinator.CalibrateSeatsAsync(request, _unitOfWork, cancellationToken);
        if (!cameraFound)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Not Found",
                Detail = $"Camera '{request.CameraId}' was not found."
            });
        }

        return Ok(new
        {
            message = "Seat calibration saved.",
            cameraId = request.CameraId,
            seatsCalibrated = updatedSeats.Count,
            seats = updatedSeats
        });
    }
}
