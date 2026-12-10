using CubeTwin.Api.DTOs;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize(Policy = AuthPolicies.OperationsStaffOrAdmin)]
public class ReportsController : ControllerBase
{
    private readonly IReportAnalyticsService _reports;

    public ReportsController(IReportAnalyticsService reports)
    {
        _reports = reports;
    }

    // GET /api/reports/summary?from=&to=
    [HttpGet("summary")]
    public async Task<ActionResult<ReportSummaryResponse>> GetSummary(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        CancellationToken ct = default)
    {
        try
        {
            return Ok(await _reports.GetSummaryAsync(from, to, ct));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(InvalidRangeProblem(ex.Message));
        }
    }

    // GET /api/reports/parcels?from=&to=
    [HttpGet("parcels")]
    public async Task<ActionResult<ParcelAnalyticsResponse>> GetParcelAnalytics(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        CancellationToken ct = default)
    {
        try
        {
            return Ok(await _reports.GetParcelAnalyticsAsync(from, to, ct));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(InvalidRangeProblem(ex.Message));
        }
    }

    // GET /api/reports/fleet-utilization?from=&to=
    [HttpGet("fleet-utilization")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    public async Task<ActionResult<FleetUtilizationResponse>> GetFleetUtilization(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        CancellationToken ct = default)
    {
        try
        {
            return Ok(await _reports.GetFleetUtilizationAsync(from, to, ct));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(InvalidRangeProblem(ex.Message));
        }
    }

    // GET /api/reports/vision-alerts?from=&to=
    [HttpGet("vision-alerts")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    public async Task<ActionResult<VisionAlertsAnalyticsResponse>> GetVisionAlerts(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        CancellationToken ct = default)
    {
        try
        {
            return Ok(await _reports.GetVisionAlertsAnalyticsAsync(from, to, ct));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(InvalidRangeProblem(ex.Message));
        }
    }

    // GET /api/reports/export?type=parcels&format=csv&from=&to=
    [HttpGet("export")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    public async Task<IActionResult> Export(
        [FromQuery] string type = "",
        [FromQuery] string format = "csv",
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _reports.ExportAsync(type, format, from, to, ct);
            return File(result.Content, result.ContentType, result.FileName);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid export parameters",
                Detail = ex.Message
            });
        }
    }

    private static ProblemDetails InvalidRangeProblem(string detail) => new()
    {
        Status = StatusCodes.Status400BadRequest,
        Title = "Invalid date range",
        Detail = detail
    };
}
