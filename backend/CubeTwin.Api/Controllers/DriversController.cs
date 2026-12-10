using CubeTwin.Api.DTOs;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/drivers")]
[Authorize(Policy = AuthPolicies.OperationsStaffOrAdmin)]
public class DriversController : ControllerBase
{
    private readonly IDriverService _drivers;

    public DriversController(IDriverService drivers)
    {
        _drivers = drivers;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DriverSummaryResponse>>> GetAll(
        [FromQuery] string? availability = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        var results = await _drivers.GetAllAsync(availability, search, cancellationToken);
        return Ok(results);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<DriverDetailResponse>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        var driver = await _drivers.GetByIdAsync(id, cancellationToken);
        if (driver is null)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Driver not found",
                Detail = $"No driver with id '{id}' exists."
            });
        }

        return Ok(driver);
    }

    [HttpPost]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<DriverDetailResponse>> Create(
        CreateDriverRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _drivers.CreateAsync(request, cancellationToken);
        if (!result.Succeeded)
            return StatusCode(result.Error!.Status ?? StatusCodes.Status400BadRequest, result.Error);

        return CreatedAtAction(nameof(GetById), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<DriverDetailResponse>> Update(
        Guid id,
        UpdateDriverRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _drivers.UpdateAsync(id, request, cancellationToken);
        if (!result.Succeeded)
            return StatusCode(result.Error!.Status ?? StatusCodes.Status400BadRequest, result.Error);

        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/activate")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<DriverSummaryResponse>> Activate(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _drivers.ActivateAsync(id, cancellationToken);
        if (!result.Succeeded)
            return StatusCode(result.Error!.Status ?? StatusCodes.Status400BadRequest, result.Error);

        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/deactivate")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<DriverSummaryResponse>> Deactivate(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _drivers.DeactivateAsync(id, cancellationToken);
        if (!result.Succeeded)
            return StatusCode(result.Error!.Status ?? StatusCodes.Status400BadRequest, result.Error);

        return Ok(result.Value);
    }

    [HttpGet("assignments/history")]
    public async Task<ActionResult<IReadOnlyList<DriverAssignmentHistoryResponse>>> GetAssignmentHistory(
        [FromQuery] Guid? driverId = null,
        [FromQuery] Guid? truckId = null,
        CancellationToken cancellationToken = default)
    {
        var history = await _drivers.GetAssignmentHistoryAsync(driverId, truckId, cancellationToken);
        return Ok(history);
    }

    [HttpPost("assignments")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<DriverAssignmentHistoryResponse>> Assign(
        AssignDriverRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _drivers.AssignAsync(request.DriverId, request.TruckId, cancellationToken);
        if (!result.Succeeded)
            return StatusCode(result.Error!.Status ?? StatusCodes.Status400BadRequest, result.Error);

        return Ok(result.Value);
    }

    [HttpPost("assignments/{id:guid}/release")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<DriverAssignmentHistoryResponse>> ReleaseAssignment(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _drivers.ReleaseAssignmentAsync(id, cancellationToken);
        if (!result.Succeeded)
            return StatusCode(result.Error!.Status ?? StatusCodes.Status400BadRequest, result.Error);

        return Ok(result.Value);
    }
}
