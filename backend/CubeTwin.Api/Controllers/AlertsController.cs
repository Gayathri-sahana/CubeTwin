using Microsoft.AspNetCore.Mvc;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AlertsController : ControllerBase
{
    private readonly IAlertService _alerts;

    public AlertsController(IAlertService alerts)
    {
        _alerts = alerts;
    }

    // GET /api/alerts
    [HttpGet]
    public async Task<ActionResult<PagedResponse<AlertSummaryItemResponse>>> GetAll(
        [FromQuery] AlertQueryParameters query, CancellationToken ct)
    {
        return await _alerts.GetAlertsAsync(query, ct);
    }

    // GET /api/alerts/summary
    [HttpGet("summary")]
    public async Task<ActionResult<AlertSummaryResponse>> GetSummary(
        [FromQuery] UserRole? role, CancellationToken ct)
    {
        return await _alerts.GetSummaryAsync(role, ct);
    }

    // GET /api/alerts/{id}
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AlertDetailResponse>> GetById(Guid id, CancellationToken ct)
    {
        var result = await _alerts.GetAlertByIdAsync(id, ct);
        return ToActionResult(result);
    }

    // POST /api/alerts
    [HttpPost]
    public async Task<ActionResult<AlertDetailResponse>> Create(
        CreateAlertRequest request, CancellationToken ct)
    {
        var result = await _alerts.CreateAlertAsync(request, ct);
        if (!result.Succeeded) return ToErrorResult(result);

        if (result.StatusCode == StatusCodes.Status201Created)
            return CreatedAtAction(nameof(GetById), new { id = result.Data!.Id }, result.Data);

        return Ok(result.Data);
    }

    // POST /api/alerts/{id}/acknowledge
    [HttpPost("{id:guid}/acknowledge")]
    public async Task<ActionResult<AlertDetailResponse>> Acknowledge(
        Guid id, [FromBody] AlertActionRequest? request, CancellationToken ct)
    {
        var result = await _alerts.AcknowledgeAsync(id, request ?? new AlertActionRequest(), ct);
        return ToActionResult(result);
    }

    // POST /api/alerts/{id}/assign
    [HttpPost("{id:guid}/assign")]
    public async Task<ActionResult<AlertDetailResponse>> Assign(
        Guid id, AssignAlertRequest request, CancellationToken ct)
    {
        var result = await _alerts.AssignAsync(id, request, ct);
        return ToActionResult(result);
    }

    // POST /api/alerts/{id}/reassign
    [HttpPost("{id:guid}/reassign")]
    public async Task<ActionResult<AlertDetailResponse>> Reassign(
        Guid id, AssignAlertRequest request, CancellationToken ct)
    {
        var result = await _alerts.ReassignAsync(id, request, ct);
        return ToActionResult(result);
    }

    // POST /api/alerts/{id}/start
    [HttpPost("{id:guid}/start")]
    public async Task<ActionResult<AlertDetailResponse>> Start(
        Guid id, [FromBody] AlertActionRequest? request, CancellationToken ct)
    {
        var result = await _alerts.StartAsync(id, request ?? new AlertActionRequest(), ct);
        return ToActionResult(result);
    }

    // POST /api/alerts/{id}/resolve
    [HttpPost("{id:guid}/resolve")]
    public async Task<ActionResult<AlertDetailResponse>> Resolve(
        Guid id, ResolveAlertRequest request, CancellationToken ct)
    {
        var result = await _alerts.ResolveAsync(id, request, ct);
        return ToActionResult(result);
    }

    // POST /api/alerts/{id}/dismiss
    [HttpPost("{id:guid}/dismiss")]
    public async Task<ActionResult<AlertDetailResponse>> Dismiss(
        Guid id, DismissAlertRequest request, CancellationToken ct)
    {
        var result = await _alerts.DismissAsync(id, request, ct);
        return ToActionResult(result);
    }

    // POST /api/alerts/{id}/escalate
    [HttpPost("{id:guid}/escalate")]
    public async Task<ActionResult<AlertDetailResponse>> Escalate(
        Guid id, [FromBody] EscalateAlertRequest? request, CancellationToken ct)
    {
        var result = await _alerts.EscalateAsync(id, request ?? new EscalateAlertRequest(), ct);
        return ToActionResult(result);
    }

    // GET /api/alerts/{id}/history
    [HttpGet("{id:guid}/history")]
    public async Task<ActionResult<List<AlertActivityHistoryResponse>>> GetHistory(
        Guid id, CancellationToken ct)
    {
        var result = await _alerts.GetHistoryAsync(id, ct);
        return ToActionResult(result);
    }

    // ----- helpers -----

    private ActionResult<T> ToActionResult<T>(AlertServiceResult<T> result) =>
        result.Succeeded ? Ok(result.Data) : ToErrorResult(result);

    private ActionResult ToErrorResult<T>(AlertServiceResult<T> result)
    {
        if (result.StatusCode == StatusCodes.Status400BadRequest && result.ValidationErrors is not null)
        {
            foreach (var (key, messages) in result.ValidationErrors)
            {
                foreach (var message in messages)
                    ModelState.AddModelError(key, message);
            }
            return ValidationProblem(ModelState);
        }

        var problem = new ProblemDetails
        {
            Status = result.StatusCode,
            Title = result.ErrorTitle ?? "Request failed",
            Detail = result.ErrorDetail
        };

        return result.StatusCode switch
        {
            StatusCodes.Status404NotFound => NotFound(problem),
            StatusCodes.Status409Conflict => Conflict(problem),
            _ => StatusCode(result.StatusCode, problem)
        };
    }
}
