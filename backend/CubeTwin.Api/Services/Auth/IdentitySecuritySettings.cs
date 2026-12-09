using CubeTwin.Api.Models.Auth;
using Microsoft.AspNetCore.Identity;

namespace CubeTwin.Api.Services.Auth;

/// <summary>Single definition of the Identity security options, shared by Program.cs and the tests.</summary>
public static class IdentitySecuritySettings
{
    public static void Apply(IdentityOptions options)
    {
        options.User.RequireUniqueEmail = true;

        // Usernames are email addresses. The default allow-list rejects legitimate addresses
        // (e.g. o'brien@example.com, name!tag@example.com), so the character restriction is
        // switched off; format, whitespace/control-character rejection, email=username parity,
        // and uniqueness are enforced by Identity's UserValidator + EmailAsUserNameValidator.
        options.User.AllowedUserNameCharacters = string.Empty;

        options.Password.RequiredLength = 12;
        options.Password.RequiredUniqueChars = 4;

        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    }
}

/// <summary>
/// Supplements Identity's built-in <see cref="UserValidator{TUser}"/> when
/// <see cref="UserOptions.AllowedUserNameCharacters"/> is disabled: rejects whitespace/control
/// characters in emails (which <see cref="System.ComponentModel.DataAnnotations.EmailAddressAttribute"/>
/// otherwise allows) and enforces <c>UserName == Email</c> at the application layer.
/// </summary>
public sealed class EmailAsUserNameValidator : IUserValidator<ApplicationUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        var errors = new List<IdentityError>();

        if (!string.IsNullOrEmpty(user.Email) &&
            user.Email.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            errors.Add(new IdentityError
            {
                Code = "InvalidEmail",
                Description = "Email must not contain whitespace or control characters."
            });
        }

        if (!string.Equals(user.UserName, user.Email, StringComparison.Ordinal))
        {
            errors.Add(new IdentityError
            {
                Code = "UserNameEmailMismatch",
                Description = "UserName must match Email."
            });
        }

        return Task.FromResult(errors.Count == 0
            ? IdentityResult.Success
            : IdentityResult.Failed(errors.ToArray()));
    }
}
