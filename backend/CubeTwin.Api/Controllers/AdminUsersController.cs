using System.Security.Claims;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/admin/users")]
[Authorize(Policy = AuthPolicies.AdminOnly)]
public sealed class AdminUsersController : ControllerBase
{
    private readonly IAdminUserService _adminUsers;

    public AdminUsersController(IAdminUserService adminUsers)
    {
        _adminUsers = adminUsers;
    }

    // GET /api/admin/users
    [HttpGet]
    public async Task<ActionResult<PagedResponse<AdminUserSummaryResponse>>> GetAll(
        [FromQuery] AdminUserQueryParameters query,
        CancellationToken ct)
    {
        var result = await _adminUsers.GetUsersAsync(query, ct);
        return Ok(result);
    }

    // GET /api/admin/users/{id}
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AdminUserDetailResponse>> GetById(Guid id, CancellationToken ct)
    {
        var result = await _adminUsers.GetUserByIdAsync(id, ct);
        return ToActionResult(result);
    }

    // POST /api/admin/users/invite
    [HttpPost("invite")]
    [ValidateCsrf]
    public async Task<ActionResult<AdminInvitationResponse>> Invite(
        [FromBody] InviteUserRequest request,
        CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var result = await _adminUsers.InviteUserAsync(request, ct);
        if (!result.Succeeded)
            return ToErrorResult(result);

        return CreatedAtAction(nameof(GetById), new { id = result.Data!.User.Id }, result.Data);
    }

    // POST /api/admin/users/{id}/resend-invite
    [HttpPost("{id:guid}/resend-invite")]
    [ValidateCsrf]
    public async Task<ActionResult<AdminInvitationResponse>> ResendInvite(Guid id, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var result = await _adminUsers.ResendInvitationAsync(id, ct);
        return ToActionResult(result);
    }

    // POST /api/admin/users/{id}/revoke-invite
    [HttpPost("{id:guid}/revoke-invite")]
    [ValidateCsrf]
    public async Task<ActionResult<AdminUserDetailResponse>> RevokeInvite(Guid id, CancellationToken ct)
    {
        if (!TryGetActorUserId(out var actorUserId))
            return UnauthorizedProblem();

        var result = await _adminUsers.RevokeInvitationAsync(id, actorUserId, ct);
        return ToActionResult(result);
    }

    // PUT /api/admin/users/{id}
    [HttpPut("{id:guid}")]
    [ValidateCsrf]
    public async Task<ActionResult<AdminUserDetailResponse>> Update(
        Guid id,
        [FromBody] UpdateUserAccountRequest request,
        CancellationToken ct)
    {
        if (!TryGetActorUserId(out var actorUserId))
            return UnauthorizedProblem();

        var result = await _adminUsers.UpdateUserAsync(id, request, actorUserId, ct);
        return ToActionResult(result);
    }

    // POST /api/admin/users/{id}/activate
    [HttpPost("{id:guid}/activate")]
    [ValidateCsrf]
    public async Task<ActionResult<AdminUserDetailResponse>> Activate(Guid id, CancellationToken ct)
    {
        var result = await _adminUsers.ActivateUserAsync(id, ct);
        return ToActionResult(result);
    }

    // POST /api/admin/users/{id}/deactivate
    [HttpPost("{id:guid}/deactivate")]
    [ValidateCsrf]
    public async Task<ActionResult<AdminUserDetailResponse>> Deactivate(Guid id, CancellationToken ct)
    {
        if (!TryGetActorUserId(out var actorUserId))
            return UnauthorizedProblem();

        var result = await _adminUsers.DeactivateUserAsync(id, actorUserId, ct);
        return ToActionResult(result);
    }

    private bool TryGetActorUserId(out Guid actorUserId)
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out actorUserId) && actorUserId != Guid.Empty;
    }

    private ActionResult UnauthorizedProblem() =>
        StatusCode(StatusCodes.Status401Unauthorized, new ProblemDetails
        {
            Status = StatusCodes.Status401Unauthorized,
            Title = "Authentication required",
            Detail = "Could not determine the authenticated administrator identity."
        });

    private ActionResult<T> ToActionResult<T>(AuthServiceResult<T> result) =>
        result.Succeeded ? Ok(result.Data) : ToErrorResult(result);

    private ActionResult ToErrorResult<T>(AuthServiceResult<T> result)
    {
        if (result.ValidationErrors is { Count: > 0 })
        {
            foreach (var message in result.ValidationErrors)
                ModelState.AddModelError("request", message);
            return ValidationProblem(ModelState);
        }

        return StatusCode(result.StatusCode, new ProblemDetails
        {
            Status = result.StatusCode,
            Title = result.ErrorTitle ?? "User management error",
            Detail = result.ErrorDetail
        });
    }
}
