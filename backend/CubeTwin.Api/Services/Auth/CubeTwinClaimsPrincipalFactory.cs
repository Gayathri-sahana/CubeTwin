using System.Security.Claims;
using CubeTwin.Api.Models.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Services.Auth;

/// <summary>
/// Emits standard Identity claims (NameIdentifier, Email, Role, SecurityStamp) plus CubeTwin's
/// designation (<c>cubetwin:designation</c>) and linked fleet driver (<c>cubetwin:driver_id</c>) claims.
/// </summary>
public sealed class CubeTwinClaimsPrincipalFactory
    : UserClaimsPrincipalFactory<ApplicationUser, ApplicationRole>
{
    public CubeTwinClaimsPrincipalFactory(
        UserManager<ApplicationUser> userManager,
        RoleManager<ApplicationRole> roleManager,
        IOptions<IdentityOptions> optionsAccessor)
        : base(userManager, roleManager, optionsAccessor)
    {
    }

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);

        if (user.OperationsDesignation.HasValue)
        {
            identity.AddClaim(new Claim(
                CubeTwinClaimTypes.Designation,
                user.OperationsDesignation.Value.ToString()));
        }

        if (user.DriverId.HasValue)
        {
            identity.AddClaim(new Claim(
                CubeTwinClaimTypes.DriverId,
                user.DriverId.Value.ToString()));
        }

        return identity;
    }
}
