using GridEye.Api.DTOs;
using GridEye.Api.Services;
using GridEye.Core.Enums;
using GridEye.Core.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace GridEye.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AlertsController : ControllerBase
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly OccupancyCoordinator _coordinator;

    public AlertsController(IUnitOfWork unitOfWork, OccupancyCoordinator coordinator)
    {
        _unitOfWork = unitOfWork;
        _coordinator = coordinator;
    }

    [HttpGet]
    public async Task<IActionResult> GetAlerts(CancellationToken cancellationToken)
    {
        await _coordinator.EnsureInitializedAsync(_unitOfWork, cancellationToken);
        var triaged = _coordinator.DrainTriagePreview();

        if (triaged.Count == 0)
        {
            var dbAlerts = await _unitOfWork.Alerts.GetOpenAlertsAsync(cancellationToken);
            return Ok(dbAlerts);
        }

        return Ok(triaged);
    }

    [HttpPost("{id:long}/verify")]
    public Task<IActionResult> VerifyAlert(long id, [FromBody] AlertActionRequestDto? request, CancellationToken cancellationToken) =>
        HandleAlertActionAsync(id, AlertStatus.Verified, request, cancellationToken);

    [HttpPost("{id:long}/dismiss")]
    public Task<IActionResult> DismissAlert(long id, [FromBody] AlertActionRequestDto? request, CancellationToken cancellationToken) =>
        HandleAlertActionAsync(id, AlertStatus.Dismissed, request, cancellationToken);

    private async Task<IActionResult> HandleAlertActionAsync(
        long id,
        AlertStatus targetStatus,
        AlertActionRequestDto? request,
        CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.StaffId))
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = "StaffId is required to verify or dismiss an alert."
            });
        }

        var outcome = await _coordinator.UpdateAlertStatusAsync(id, targetStatus, request, _unitOfWork, cancellationToken);
        if (!outcome.Found)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Not Found",
                Detail = outcome.ErrorMessage
            });
        }

        if (outcome.Conflict)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Conflict",
                Detail = outcome.ErrorMessage
            });
        }

        return Ok(outcome.Alert);
    }
}
