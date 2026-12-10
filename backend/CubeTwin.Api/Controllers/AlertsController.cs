using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = AuthPolicies.OperationsStaffOrAdmin)]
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
        if (IsObsoleteRole(query.RecipientRole) || IsObsoleteRole(query.AssignedToRole))
        {
            var obsoleteRole = IsObsoleteRole(query.RecipientRole) ? query.RecipientRole : query.AssignedToRole;
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Obsolete role filter",
                Detail = $"Role '{obsoleteRole}' is a legacy role and cannot be used to filter alerts."
            });
        }

        var isOperator = IsAuthenticatedOperator();
        if (isOperator && query.RecipientRole == UserRole.SystemAdministrator)
        {
            return ForbiddenProblem("Operators cannot filter or view SystemAdministrator-only alerts.");
        }

        return await _alerts.GetAlertsAsync(query, excludeAdminOnly: isOperator, ct);
    }

    // GET /api/alerts/summary
    [HttpGet("summary")]
    public async Task<ActionResult<AlertSummaryResponse>> GetSummary(
        [FromQuery] UserRole? role, CancellationToken ct)
    {
        if (IsObsoleteRole(role))
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Obsolete role filter",
                Detail = $"Role '{role}' is a legacy role and cannot be used to filter alert summaries."
            });
        }

        var isOperator = IsAuthenticatedOperator();
        if (isOperator && role == UserRole.SystemAdministrator)
        {
            return ForbiddenProblem("Operators cannot view SystemAdministrator alert summaries.");
        }

        return await _alerts.GetSummaryAsync(role, excludeAdminOnly: isOperator, ct);
    }

    // GET /api/alerts/{id}
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AlertDetailResponse>> GetById(Guid id, CancellationToken ct)
    {
        var result = await _alerts.GetAlertByIdAsync(id, excludeAdminOnly: IsAuthenticatedOperator(), ct);
        return ToActionResult(result);
    }

    // POST /api/alerts
    [HttpPost]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<AlertDetailResponse>> Create(
        CreateAlertRequest request, CancellationToken ct)
    {
        var (actor, authError) = TryResolveAuthenticatedActor();
        if (authError is not null) return authError;

        request.ActorRole = actor!.Role;
        request.ActorUserId = actor.UserId;
        request.ActorDisplayName = actor.DisplayName;

        var result = await _alerts.CreateAlertAsync(request, ct);
        if (!result.Succeeded) return ToErrorResult(result);

        if (result.StatusCode == StatusCodes.Status201Created)
            return CreatedAtAction(nameof(GetById), new { id = result.Data!.Id }, result.Data);

        return Ok(result.Data);
    }

    // POST /api/alerts/{id}/acknowledge
    [HttpPost("{id:guid}/acknowledge")]
    [ValidateCsrf]
    public async Task<ActionResult<AlertDetailResponse>> Acknowledge(
        Guid id, [FromBody] AlertActionRequest? request, CancellationToken ct)
    {
        var (actor, authError) = TryResolveAuthenticatedActor();
        if (authError is not null) return authError;

        var adminOnlyError = await EnsureOperatorMayAccessAlertAsync(id, actor!, ct);
        if (adminOnlyError is not null) return adminOnlyError;

        var effectiveRequest = request ?? new AlertActionRequest();
        effectiveRequest.ActorRole = actor!.Role;
        effectiveRequest.ActorUserId = actor.UserId;
        effectiveRequest.ActorDisplayName = actor.DisplayName;

        var result = await _alerts.AcknowledgeAsync(id, effectiveRequest, ct);
        return ToActionResult(result);
    }

    // POST /api/alerts/{id}/assign
    [HttpPost("{id:guid}/assign")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<AlertDetailResponse>> Assign(
        Guid id, AssignAlertRequest request, CancellationToken ct)
    {
        var (actor, authError) = TryResolveAuthenticatedActor();
        if (authError is not null) return authError;

        request.ActorRole = actor!.Role;
        request.ActorUserId = actor.UserId;
        request.ActorDisplayName = actor.DisplayName;

        var result = await _alerts.AssignAsync(id, request, ct);
        return ToActionResult(result);
    }

    // POST /api/alerts/{id}/reassign
    [HttpPost("{id:guid}/reassign")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<AlertDetailResponse>> Reassign(
        Guid id, AssignAlertRequest request, CancellationToken ct)
    {
        var (actor, authError) = TryResolveAuthenticatedActor();
        if (authError is not null) return authError;

        request.ActorRole = actor!.Role;
        request.ActorUserId = actor.UserId;
        request.ActorDisplayName = actor.DisplayName;

        var result = await _alerts.ReassignAsync(id, request, ct);
        return ToActionResult(result);
    }

    // POST /api/alerts/{id}/start
    [HttpPost("{id:guid}/start")]
    [ValidateCsrf]
    public async Task<ActionResult<AlertDetailResponse>> Start(
        Guid id, [FromBody] AlertActionRequest? request, CancellationToken ct)
    {
        var (actor, authError) = TryResolveAuthenticatedActor();
        if (authError is not null) return authError;

        var adminOnlyError = await EnsureOperatorMayAccessAlertAsync(id, actor!, ct);
        if (adminOnlyError is not null) return adminOnlyError;

        var effectiveRequest = request ?? new AlertActionRequest();
        effectiveRequest.ActorRole = actor!.Role;
        effectiveRequest.ActorUserId = actor.UserId;
        effectiveRequest.ActorDisplayName = actor.DisplayName;

        var result = await _alerts.StartAsync(id, effectiveRequest, ct);
        return ToActionResult(result);
    }

    // POST /api/alerts/{id}/resolve
    [HttpPost("{id:guid}/resolve")]
    [ValidateCsrf]
    public async Task<ActionResult<AlertDetailResponse>> Resolve(
        Guid id, ResolveAlertRequest request, CancellationToken ct)
    {
        var (actor, authError) = TryResolveAuthenticatedActor();
        if (authError is not null) return authError;

        var adminOnlyError = await EnsureOperatorMayAccessAlertAsync(id, actor!, ct);
        if (adminOnlyError is not null) return adminOnlyError;

        request.ActorRole = actor!.Role;
        request.ActorUserId = actor.UserId;
        request.ActorDisplayName = actor.DisplayName;

        var result = await _alerts.ResolveAsync(id, request, ct);
        return ToActionResult(result);
    }

    // POST /api/alerts/{id}/dismiss
    [HttpPost("{id:guid}/dismiss")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<AlertDetailResponse>> Dismiss(
        Guid id, DismissAlertRequest request, CancellationToken ct)
    {
        var (actor, authError) = TryResolveAuthenticatedActor();
        if (authError is not null) return authError;

        request.ActorRole = actor!.Role;
        request.ActorUserId = actor.UserId;
        request.ActorDisplayName = actor.DisplayName;

        var result = await _alerts.DismissAsync(id, request, ct);
        return ToActionResult(result);
    }

    // POST /api/alerts/{id}/escalate
    [HttpPost("{id:guid}/escalate")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<AlertDetailResponse>> Escalate(
        Guid id, [FromBody] EscalateAlertRequest? request, CancellationToken ct)
    {
        var (actor, authError) = TryResolveAuthenticatedActor();
        if (authError is not null) return authError;

        var effectiveRequest = request ?? new EscalateAlertRequest();
        effectiveRequest.ActorRole = actor!.Role;
        effectiveRequest.ActorUserId = actor.UserId;
        effectiveRequest.ActorDisplayName = actor.DisplayName;

        var result = await _alerts.EscalateAsync(id, effectiveRequest, ct);
        return ToActionResult(result);
    }

    // GET /api/alerts/{id}/history
    [HttpGet("{id:guid}/history")]
    public async Task<ActionResult<List<AlertActivityHistoryResponse>>> GetHistory(
        Guid id, CancellationToken ct)
    {
        var result = await _alerts.GetHistoryAsync(id, excludeAdminOnly: IsAuthenticatedOperator(), ct);
        return ToActionResult(result);
    }

    // ----- helpers -----

    private static bool IsObsoleteRole(UserRole? role) =>
        role is UserRole.Dispatcher or UserRole.ManagementViewer;

    private async Task<ActionResult?> EnsureOperatorMayAccessAlertAsync(
        Guid alertId,
        AuthenticatedActor actor,
        CancellationToken ct)
    {
        if (actor.Role != UserRole.WarehouseOperator)
            return null;

        var accessCheck = await _alerts.GetAlertByIdAsync(alertId, excludeAdminOnly: true, ct);
        if (!accessCheck.Succeeded && accessCheck.StatusCode == StatusCodes.Status403Forbidden)
            return ToErrorResult(accessCheck);

        return null;
    }

    private bool IsAuthenticatedOperator()
    {
        if (User?.Identity?.IsAuthenticated != true)
            return false;

        if (!User.IsInRole(nameof(AppRole.OperationsStaff)))
            return false;

        var rawDesignation = User.FindFirstValue(CubeTwinClaimTypes.Designation);
        return string.Equals(rawDesignation, nameof(OperationsDesignation.Operator), StringComparison.Ordinal);
    }

    private sealed record AuthenticatedActor(Guid UserId, UserRole Role, string? DisplayName);

    private (AuthenticatedActor? Actor, ActionResult? Error) TryResolveAuthenticatedActor()
    {
        if (User?.Identity?.IsAuthenticated != true)
        {
            return (null, StatusCode(StatusCodes.Status401Unauthorized, new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Authentication required",
                Detail = "Could not identify the authenticated user."
            }));
        }

        var rawUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(rawUserId, out var userId) || userId == Guid.Empty)
        {
            return (null, StatusCode(StatusCodes.Status401Unauthorized, new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Authentication required",
                Detail = "Authenticated user identifier is missing or invalid."
            }));
        }

        var appRoles = User.FindAll(ClaimTypes.Role)
            .Select(c => c.Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (appRoles.Count != 1 || !LoginRoleMapper.TryParseRoleName(appRoles[0], out var appRole))
        {
            return (null, ForbiddenProblem("Your account does not have a single valid login role."));
        }

        OperationsDesignation? designation = null;
        if (appRole == AppRole.OperationsStaff)
        {
            var rawDesignation = User.FindFirstValue(CubeTwinClaimTypes.Designation);
            if (!Enum.TryParse<OperationsDesignation>(rawDesignation, ignoreCase: false, out var parsed)
                || !Enum.IsDefined(parsed))
            {
                return (null, ForbiddenProblem("Your Operations Staff designation is not valid."));
            }
            designation = parsed;
        }

        var effectiveRole = LoginRoleMapper.ToUserRole(appRole, designation);
        var displayName = User.FindFirstValue(ClaimTypes.Email)
            ?? User.FindFirstValue(ClaimTypes.Name);

        return (new AuthenticatedActor(userId, effectiveRole, displayName), null);
    }

    private ActionResult ForbiddenProblem(string detail) =>
        StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "Access denied",
            Detail = detail
        });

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
