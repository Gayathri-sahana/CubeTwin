using System.Security.Claims;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class NotificationsController : ControllerBase
{
    private static readonly UserRole[] ActiveRoles =
    [
        UserRole.SystemAdministrator,
        UserRole.OperationsSupervisor,
        UserRole.WarehouseOperator,
        UserRole.DeliveryDriver
    ];

    private static readonly UserRole[] SupervisorAllowedRoles =
    [
        UserRole.OperationsSupervisor,
        UserRole.WarehouseOperator,
        UserRole.DeliveryDriver
    ];

    private readonly IAlertService _alerts;

    public NotificationsController(IAlertService alerts)
    {
        _alerts = alerts;
    }

    // GET /api/notifications
    [HttpGet]
    public async Task<ActionResult<PagedResponse<AlertNotificationResponse>>> GetAll(
        [FromQuery] NotificationQueryParameters query, CancellationToken ct)
    {
        var (scope, error) = ResolveScope(query.Role);
        if (error is not null) return error;

        return await _alerts.GetNotificationsForUserAsync(scope!, query, ct);
    }

    // GET /api/notifications/unread-count
    [HttpGet("unread-count")]
    public async Task<ActionResult<UnreadCountResponse>> GetUnreadCount(
        [FromQuery] UserRole? role, CancellationToken ct)
    {
        var (scope, error) = ResolveScope(role);
        if (error is not null) return error;

        return await _alerts.GetUnreadCountForUserAsync(scope!, ct);
    }

    // POST /api/notifications/{id}/read
    [HttpPost("{id:guid}/read")]
    [ValidateCsrf]
    public async Task<ActionResult<AlertNotificationResponse>> MarkRead(Guid id, CancellationToken ct)
    {
        var (scope, error) = ResolveScope(requestedRole: null);
        if (error is not null) return error;

        var result = await _alerts.MarkNotificationReadForUserAsync(id, scope!, ct);
        if (!result.Succeeded)
        {
            return StatusCode(result.StatusCode, new ProblemDetails
            {
                Status = result.StatusCode,
                Title = result.ErrorTitle ?? "Notification request failed",
                Detail = result.ErrorDetail
            });
        }

        return Ok(result.Data);
    }

    // POST /api/notifications/read-all
    [HttpPost("read-all")]
    [ValidateCsrf]
    public async Task<ActionResult<MarkAllReadResponse>> MarkAllRead(
        [FromQuery] UserRole? role, CancellationToken ct)
    {
        var (scope, error) = ResolveScope(role);
        if (error is not null) return error;

        return await _alerts.MarkAllNotificationsReadForUserAsync(scope!, ct);
    }

    private (NotificationAccessScope? Scope, ActionResult? Error) ResolveScope(UserRole? requestedRole)
    {
        var rawUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(rawUserId, out var userId) || userId == Guid.Empty)
        {
            return (null, StatusCode(StatusCodes.Status401Unauthorized, new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Authentication required",
                Detail = "Could not identify the authenticated user."
            }));
        }

        if (requestedRole is UserRole.Dispatcher or UserRole.ManagementViewer)
        {
            return (null, BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Obsolete role filter",
                Detail = $"Role '{requestedRole}' is a legacy role and cannot be used to filter notifications."
            }));
        }

        if (User.IsInRole(nameof(AppRole.Administrator)))
        {
            return (new NotificationAccessScope(userId, ActiveRoles, requestedRole), null);
        }

        if (User.IsInRole(nameof(AppRole.OperationsStaff)))
        {
            var rawDesignation = User.FindFirstValue(CubeTwinClaimTypes.Designation);
            if (!Enum.TryParse<OperationsDesignation>(rawDesignation, ignoreCase: false, out var designation)
                || !Enum.IsDefined(designation))
            {
                return (null, ForbiddenProblem("Your Operations Staff designation is not valid."));
            }

            if (designation == OperationsDesignation.Supervisor)
            {
                if (requestedRole == UserRole.SystemAdministrator)
                {
                    return (null, ForbiddenProblem("Supervisors cannot access SystemAdministrator notifications."));
                }

                return (new NotificationAccessScope(userId, SupervisorAllowedRoles, requestedRole), null);
            }

            // Operator: strictly locked to WarehouseOperator (ignore any spoofed role query parameter).
            var operatorRole = LoginRoleMapper.ToUserRole(AppRole.OperationsStaff, OperationsDesignation.Operator);
            return (new NotificationAccessScope(userId, [operatorRole], operatorRole), null);
        }

        if (User.IsInRole(nameof(AppRole.Driver)))
        {
            // Driver: strictly locked to DeliveryDriver and explicit RecipientUserId == userId
            // so broadcast or other drivers' notifications are never exposed.
            var driverRole = LoginRoleMapper.ToUserRole(AppRole.Driver, null);
            return (new NotificationAccessScope(userId, [driverRole], driverRole, RequireExplicitUserMatch: true), null);
        }

        return (null, ForbiddenProblem("Your account does not have a valid login role."));
    }

    private ActionResult ForbiddenProblem(string detail) =>
        StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "Access denied",
            Detail = detail
        });
}
