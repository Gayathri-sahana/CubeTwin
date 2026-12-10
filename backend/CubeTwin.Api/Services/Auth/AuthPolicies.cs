using CubeTwin.Api.Models.Auth;
using Microsoft.AspNetCore.Authorization;

namespace CubeTwin.Api.Services.Auth;

/// <summary>Custom CubeTwin claim types emitted on authenticated principals.</summary>
public static class CubeTwinClaimTypes
{
    public const string Designation = "cubetwin:designation";
    public const string DriverId = "cubetwin:driver_id";
}

/// <summary>Identity token purpose identifiers used with <see cref="Microsoft.AspNetCore.Identity.DataProtectorTokenProvider{TUser}"/>.</summary>
public static class AuthTokenPurposes
{
    public const string AccountInvitation = "CubeTwin.AccountInvitation";
}

/// <summary>Named authorization policies for CubeTwin RBAC.</summary>
public static class AuthPolicies
{
    public const string AdminOnly = "AdminOnly";
    public const string OperationsStaffOrAdmin = "OperationsStaffOrAdmin";
    public const string SupervisorOrAdmin = "SupervisorOrAdmin";
    public const string DriverOnly = "DriverOnly";
    public const string ControlTowerAccess = "ControlTowerAccess";

    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(AdminOnly, policy =>
            policy.RequireAuthenticatedUser()
                .RequireRole(nameof(AppRole.Administrator)));

        options.AddPolicy(OperationsStaffOrAdmin, policy =>
            policy.RequireAuthenticatedUser()
                .RequireRole(nameof(AppRole.Administrator), nameof(AppRole.OperationsStaff)));

        options.AddPolicy(SupervisorOrAdmin, policy =>
            policy.RequireAuthenticatedUser()
                .RequireAssertion(context =>
                    context.User.IsInRole(nameof(AppRole.Administrator)) ||
                    (context.User.IsInRole(nameof(AppRole.OperationsStaff)) &&
                     context.User.HasClaim(CubeTwinClaimTypes.Designation, nameof(OperationsDesignation.Supervisor)))));

        options.AddPolicy(DriverOnly, policy =>
            policy.RequireAuthenticatedUser()
                .RequireRole(nameof(AppRole.Driver))
                .RequireAssertion(context =>
                {
                    var raw = context.User.FindFirst(CubeTwinClaimTypes.DriverId)?.Value;
                    return Guid.TryParse(raw, out var driverId) && driverId != Guid.Empty;
                }));

        options.AddPolicy(ControlTowerAccess, policy =>
            policy.RequireAuthenticatedUser()
                .RequireRole(nameof(AppRole.Administrator), nameof(AppRole.OperationsStaff)));
    }
}
