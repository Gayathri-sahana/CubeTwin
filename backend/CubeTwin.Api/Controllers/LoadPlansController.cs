using CubeTwin.Api.DTOs;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/load-plans")]
[Authorize(Policy = AuthPolicies.OperationsStaffOrAdmin)]
public class LoadPlansController : ControllerBase
{
    private readonly ILoadPlanService _loadPlans;

    public LoadPlansController(ILoadPlanService loadPlans)
    {
        _loadPlans = loadPlans;
    }

    // POST /api/load-plans/generate
    [HttpPost("generate")]
    [ValidateCsrf]
    public async Task<ActionResult<LoadPlanResponse>> Generate(GenerateLoadPlanRequest request, CancellationToken ct)
    {
        try
        {
            var result = await _loadPlans.GenerateAsync(request, ct);
            if (result.IsSaved && result.Id.HasValue)
                return CreatedAtAction(nameof(GetById), new { id = result.Id.Value }, result);

            return Ok(result);
        }
        catch (LoadPlanNotFoundException ex)
        {
            return NotFound(Problem(StatusCodes.Status404NotFound, "Not found", ex.Message));
        }
        catch (LoadPlanValidationException ex)
        {
            return BadRequest(Problem(StatusCodes.Status400BadRequest, "Validation failed", ex.Message));
        }
        catch (LoadPlanConflictException ex)
        {
            return Conflict(Problem(StatusCodes.Status409Conflict, "Load plan conflict", ex.Message));
        }
    }

    // GET /api/load-plans
    [HttpGet]
    public async Task<ActionResult<List<LoadPlanResponse>>> GetAll(CancellationToken ct)
    {
        return await _loadPlans.GetAllAsync(ct);
    }

    // GET /api/load-plans/{id}
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<LoadPlanResponse>> GetById(Guid id, CancellationToken ct)
    {
        var plan = await _loadPlans.GetByIdAsync(id, ct);
        if (plan is null)
            return NotFound(Problem(StatusCodes.Status404NotFound, "Loading plan not found", $"No loading plan exists with id '{id}'."));

        return plan;
    }

    // POST /api/load-plans/{id}/confirm
    [HttpPost("{id:guid}/confirm")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<LoadPlanResponse>> Confirm(Guid id, CancellationToken ct)
    {
        try
        {
            return await _loadPlans.ConfirmAsync(id, ct);
        }
        catch (LoadPlanNotFoundException ex)
        {
            return NotFound(Problem(StatusCodes.Status404NotFound, "Loading plan not found", ex.Message));
        }
        catch (LoadPlanConflictException ex)
        {
            return Conflict(Problem(StatusCodes.Status409Conflict, "Confirmation conflict", ex.Message));
        }
    }

    // DELETE /api/load-plans/{id}
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        try
        {
            await _loadPlans.DeleteAsync(id, ct);
            return NoContent();
        }
        catch (LoadPlanNotFoundException ex)
        {
            return NotFound(Problem(StatusCodes.Status404NotFound, "Loading plan not found", ex.Message));
        }
        catch (LoadPlanConflictException ex)
        {
            return Conflict(Problem(StatusCodes.Status409Conflict, "Cannot delete loading plan", ex.Message));
        }
    }

    private static ProblemDetails Problem(int status, string title, string detail) => new()
    {
        Status = status,
        Title = title,
        Detail = detail
    };
}
