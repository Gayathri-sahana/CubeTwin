using System.Security.Claims;
using CubeTwin.Api.Models.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Services.Auth;

/// <summary>
/// Extends ASP.NET Core Identity's built-in <see cref="SecurityStampValidator{TUser}"/> without
/// replacing it: runs base SecurityStamp validation first, then enforces account activation,
/// completed password setup (<c>MustSetPassword == false</c>), and active linked fleet driver status.
/// </summary>
public sealed class CubeTwinSecurityStampValidator : SecurityStampValidator<ApplicationUser>
{
    private readonly LoginAccountRules _rules;

    public CubeTwinSecurityStampValidator(
        IOptions<SecurityStampValidatorOptions> options,
        SignInManager<ApplicationUser> signInManager,
        ILoggerFactory logger,
        LoginAccountRules rules)
        : base(options, signInManager, logger)
    {
        _rules = rules;
    }

    protected override async Task<ApplicationUser?> VerifySecurityStamp(ClaimsPrincipal? principal)
    {
        var user = await base.VerifySecurityStamp(principal);
        if (user is null)
            return null;

        if (!user.IsActive || user.MustSetPassword || !await _rules.CanSignInAsync(user))
            return null;

        return user;
    }
}
