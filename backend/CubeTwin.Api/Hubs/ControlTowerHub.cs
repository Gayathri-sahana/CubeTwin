using System.Security.Claims;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace CubeTwin.Api.Hubs;

/// <summary>
/// Read-only SignalR hub for pushing Control Tower operational update notifications
/// to authenticated Administrator and Operations Staff connections via server-controlled groups.
/// Clients receive update hints and fetch fresh state via authorized REST endpoints.
/// </summary>
[Authorize(Policy = AuthPolicies.ControlTowerAccess)]
public class ControlTowerHub : Hub
{
    public const string OperationsAllGroup = "operations-all";
    public const string SupervisorsGroup = "supervisors";
    public const string AdminsGroup = "admins";

    public override async Task OnConnectedAsync()
    {
        var groups = ResolveAuthorizedGroups(Context.User);
        if (groups is null)
        {
            Context.Abort();
            return;
        }

        foreach (var group in groups)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, group, Context.ConnectionAborted);
        }

        await base.OnConnectedAsync();
    }

    /// <summary>
    /// Validates authenticated Identity claims and returns the server-controlled SignalR groups
    /// for this principal, or null if the claims are missing, inconsistent, or disallowed.
    /// </summary>
    internal static IReadOnlyList<string>? ResolveAuthorizedGroups(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true)
            return null;

        var rawUserId = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(rawUserId, out var userId) || userId == Guid.Empty)
            return null;

        var isAdmin = user.IsInRole(nameof(AppRole.Administrator));
        var isOps = user.IsInRole(nameof(AppRole.OperationsStaff));
        var isDriver = user.IsInRole(nameof(AppRole.Driver));

        // Drivers are never permitted on ControlTowerHub, and accounts must hold exactly one login role.
        if (isDriver || isAdmin == isOps)
            return null;

        // Control Tower principals must never carry a Driver link claim.
        if (!string.IsNullOrWhiteSpace(user.FindFirst(CubeTwinClaimTypes.DriverId)?.Value))
            return null;

        var designationClaim = user.FindFirst(CubeTwinClaimTypes.Designation)?.Value;

        if (isAdmin)
        {
            if (!string.IsNullOrWhiteSpace(designationClaim))
                return null;

            return [OperationsAllGroup, AdminsGroup];
        }

        if (string.IsNullOrWhiteSpace(designationClaim)
            || !Enum.TryParse<OperationsDesignation>(designationClaim, ignoreCase: false, out var designation)
            || !Enum.IsDefined(designation))
        {
            return null;
        }

        return designation switch
        {
            OperationsDesignation.Supervisor => [OperationsAllGroup, SupervisorsGroup],
            OperationsDesignation.Operator => [OperationsAllGroup],
            _ => null
        };
    }
}
