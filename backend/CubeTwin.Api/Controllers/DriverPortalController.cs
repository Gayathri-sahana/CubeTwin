using System.Security.Claims;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CubeTwin.Api.Controllers;

/// <summary>
/// Driver-only self-service portal endpoints. Identity and fleet driver linkage are derived
/// exclusively from authenticated claims (<c>NameIdentifier</c> and <c>cubetwin:driver_id</c>).
/// </summary>
[ApiController]
[Route("api/driver/me")]
[Authorize(Policy = AuthPolicies.DriverOnly)]
public sealed class DriverPortalController : ControllerBase
{
    private readonly IDriverPortalService _portal;

    public DriverPortalController(IDriverPortalService portal)
    {
        _portal = portal;
    }

    // GET /api/driver/me/dashboard
    [HttpGet("dashboard")]
    public async Task<ActionResult<DriverPortalDashboardResponse>> GetDashboard(CancellationToken ct)
    {
        if (!TryGetDriverClaims(out var userId, out var driverId))
            return ForbiddenDriverIdentity();

        var result = await _portal.GetDashboardAsync(userId, driverId, ct);
        return ToActionResult(result);
    }

    // GET /api/driver/me/routes/{routeId}
    [HttpGet("routes/{routeId:guid}")]
    public async Task<ActionResult<RouteDetailResponse>> GetRoute(Guid routeId, CancellationToken ct)
    {
        if (!TryGetDriverClaims(out var userId, out var driverId))
            return ForbiddenDriverIdentity();

        var result = await _portal.GetRouteDetailAsync(userId, driverId, routeId, ct);
        return ToActionResult(result);
    }

    // PUT /api/driver/me/routes/{routeId}/stops/{stopId}
    [HttpPut("routes/{routeId:guid}/stops/{stopId:guid}")]
    [ValidateCsrf]
    public async Task<ActionResult<RouteStopResponse>> UpdateStopStatus(
        Guid routeId,
        Guid stopId,
        [FromBody] DriverStopStatusUpdateRequest request,
        CancellationToken ct)
    {
        if (!TryGetDriverClaims(out var userId, out var driverId))
            return ForbiddenDriverIdentity();

        var result = await _portal.UpdateStopStatusAsync(userId, driverId, routeId, stopId, request, ct);
        return ToActionResult(result);
    }

    // POST /api/driver/me/routes/{routeId}/stops/{stopId}/parcels/{parcelId}/delivery-exception
    [HttpPost("routes/{routeId:guid}/stops/{stopId:guid}/parcels/{parcelId:guid}/delivery-exception")]
    [ValidateCsrf]
    public async Task<ActionResult<AlertDetailResponse>> ReportDeliveryException(
        Guid routeId,
        Guid stopId,
        Guid parcelId,
        [FromBody] ReportDeliveryExceptionRequest request,
        CancellationToken ct)
    {
        if (!TryGetDriverClaims(out var userId, out var driverId))
            return ForbiddenDriverIdentity();

        var result = await _portal.ReportDeliveryExceptionAsync(
            userId, driverId, routeId, stopId, parcelId, request, ct);
        return ToActionResult(result);
    }

    private bool TryGetDriverClaims(out Guid userId, out Guid driverId)
    {
        var rawUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var rawDriverId = User.FindFirstValue(CubeTwinClaimTypes.DriverId);

        userId = Guid.Empty;
        driverId = Guid.Empty;

        return Guid.TryParse(rawUserId, out userId) && userId != Guid.Empty &&
               Guid.TryParse(rawDriverId, out driverId) && driverId != Guid.Empty;
    }

    private ActionResult ForbiddenDriverIdentity() =>
        StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "Invalid driver identity",
            Detail = "Authenticated driver claims are missing or invalid."
        });

    private ActionResult<T> ToActionResult<T>(AuthServiceResult<T> result) =>
        result.Succeeded
            ? Ok(result.Data)
            : StatusCode(result.StatusCode, new ProblemDetails
            {
                Status = result.StatusCode,
                Title = result.ErrorTitle ?? "Driver portal error",
                Detail = result.ErrorDetail
            });
}
