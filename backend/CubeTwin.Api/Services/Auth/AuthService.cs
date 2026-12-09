using System.Security.Claims;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CubeTwin.Api.Services.Auth;

public sealed class AuthService : IAuthService
{
    private const string InvalidCredentialsDetail = "Invalid email or password.";
    private const string AccountLockedDetail = "This account is temporarily locked due to multiple failed sign-in attempts. Please try again later.";
    private const string InvalidInvitationDetail = "This invitation link is invalid or has expired.";

    private readonly CubeTwinDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly LoginAccountRules _rules;

    public AuthService(
        CubeTwinDbContext db,
        UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signInManager,
        LoginAccountRules rules)
    {
        _db = db;
        _users = users;
        _signInManager = signInManager;
        _rules = rules;
    }

    public async Task<AuthServiceResult<CurrentUserResponse>> LoginAsync(
        LoginRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return AuthServiceResult<CurrentUserResponse>.Fail(
                StatusCodes.Status401Unauthorized,
                "Authentication failed",
                InvalidCredentialsDetail);
        }

        var email = request.Email.Trim();
        var user = await _users.FindByEmailAsync(email);
        if (user is null)
        {
            return AuthServiceResult<CurrentUserResponse>.Fail(
                StatusCodes.Status401Unauthorized,
                "Authentication failed",
                InvalidCredentialsDetail);
        }

        if (await _users.IsLockedOutAsync(user))
        {
            return AuthServiceResult<CurrentUserResponse>.Fail(
                StatusCodes.Status423Locked,
                "Account locked",
                AccountLockedDetail);
        }

        if (user.MustSetPassword)
        {
            // Return the same generic 401 as unknown emails/wrong passwords so unauthenticated
            // callers cannot enumerate pending invited accounts before password setup.
            return AuthServiceResult<CurrentUserResponse>.Fail(
                StatusCodes.Status401Unauthorized,
                "Authentication failed",
                InvalidCredentialsDetail);
        }

        // Verify password and apply Identity lockout policy without issuing a cookie yet.
        var passwordCheck = await _signInManager.CheckPasswordSignInAsync(
            user, request.Password, lockoutOnFailure: true);

        if (passwordCheck.IsLockedOut)
        {
            return AuthServiceResult<CurrentUserResponse>.Fail(
                StatusCodes.Status423Locked,
                "Account locked",
                AccountLockedDetail);
        }

        if (!passwordCheck.Succeeded)
        {
            return AuthServiceResult<CurrentUserResponse>.Fail(
                StatusCodes.Status401Unauthorized,
                "Authentication failed",
                InvalidCredentialsDetail);
        }

        if (!user.IsActive || !await _rules.CanSignInAsync(user, ct))
        {
            return AuthServiceResult<CurrentUserResponse>.Fail(
                StatusCodes.Status403Forbidden,
                "Sign-in not permitted",
                "This account is not permitted to sign in.");
        }

        var profile = await BuildProfileAsync(user);
        if (profile is null)
        {
            return AuthServiceResult<CurrentUserResponse>.Fail(
                StatusCodes.Status403Forbidden,
                "Sign-in not permitted",
                "This account does not have a valid login role configuration.");
        }

        user.LastLoginAt = DateTimeOffset.UtcNow;
        var updated = await _users.UpdateAsync(user);
        if (!updated.Succeeded)
        {
            return AuthServiceResult<CurrentUserResponse>.Fail(
                StatusCodes.Status500InternalServerError,
                "Sign-in failed",
                "Could not complete sign-in. Please try again.");
        }

        var principal = await _signInManager.CreateUserPrincipalAsync(user);
        await _signInManager.SignInAsync(user, isPersistent: false);
        _signInManager.Context.User = principal;

        return AuthServiceResult<CurrentUserResponse>.Ok(profile with { LastLoginAt = user.LastLoginAt });
    }

    public async Task LogoutAsync()
    {
        await _signInManager.SignOutAsync();
        _signInManager.Context.User = new ClaimsPrincipal(new ClaimsIdentity());
    }

    public async Task<AuthServiceResult<CurrentUserResponse>> GetCurrentUserAsync(
        ClaimsPrincipal principal,
        CancellationToken ct = default)
    {
        var user = await _users.GetUserAsync(principal);
        if (user is null || !user.IsActive || user.MustSetPassword || !await _rules.CanSignInAsync(user, ct))
        {
            await _signInManager.SignOutAsync();
            return AuthServiceResult<CurrentUserResponse>.Fail(
                StatusCodes.Status401Unauthorized,
                "Authentication required",
                "Your session is no longer valid. Please sign in again.");
        }

        var profile = await BuildProfileAsync(user);
        if (profile is null)
        {
            await _signInManager.SignOutAsync();
            return AuthServiceResult<CurrentUserResponse>.Fail(
                StatusCodes.Status401Unauthorized,
                "Authentication required",
                "Your session is no longer valid. Please sign in again.");
        }

        return AuthServiceResult<CurrentUserResponse>.Ok(profile);
    }

    public async Task<AuthServiceResult<ValidateInvitationResponse>> ValidateInvitationAsync(
        ValidateInvitationRequest request,
        CancellationToken ct = default)
    {
        var user = await FindAndValidateInvitedUserAsync(request.Email, request.Token, ct);
        if (user is null)
        {
            return AuthServiceResult<ValidateInvitationResponse>.Fail(
                StatusCodes.Status400BadRequest,
                "Invalid invitation",
                InvalidInvitationDetail);
        }

        return AuthServiceResult<ValidateInvitationResponse>.Ok(
            new ValidateInvitationResponse(true, user.Email!));
    }

    public async Task<AuthServiceResult<AcceptInvitationResponse>> AcceptInvitationAsync(
        AcceptInvitationRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Password))
        {
            return AuthServiceResult<AcceptInvitationResponse>.Fail(
                StatusCodes.Status400BadRequest,
                "Invalid password",
                "A password is required.",
                ["A password is required."]);
        }

        var user = await FindAndValidateInvitedUserAsync(request.Email, request.Token, ct);
        if (user is null)
        {
            return AuthServiceResult<AcceptInvitationResponse>.Fail(
                StatusCodes.Status400BadRequest,
                "Invalid invitation",
                InvalidInvitationDetail);
        }

        var ownsTransaction = _db.Database.IsRelational() && _db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await _db.Database.BeginTransactionAsync(ct) : null;

        if (await _users.HasPasswordAsync(user))
        {
            var removed = await _users.RemovePasswordAsync(user);
            if (!removed.Succeeded)
            {
                return AuthServiceResult<AcceptInvitationResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "Password setup failed",
                    "Could not set password.",
                    removed.Errors.Select(e => e.Description).ToArray());
            }
        }

        var passwordResult = await _users.AddPasswordAsync(user, request.Password);
        if (!passwordResult.Succeeded)
        {
            var descriptions = passwordResult.Errors.Select(e => e.Description).ToArray();
            return AuthServiceResult<AcceptInvitationResponse>.Fail(
                StatusCodes.Status400BadRequest,
                "Password does not meet security requirements",
                string.Join(" ", descriptions),
                descriptions);
        }

        user.MustSetPassword = false;
        user.EmailConfirmed = true;

        var updateResult = await _users.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            var descriptions = updateResult.Errors.Select(e => e.Description).ToArray();
            return AuthServiceResult<AcceptInvitationResponse>.Fail(
                StatusCodes.Status400BadRequest,
                "Password setup failed",
                string.Join(" ", descriptions),
                descriptions);
        }

        // Rotating SecurityStamp invalidates the invitation token immediately so it is single-use.
        var stampResult = await _users.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            return AuthServiceResult<AcceptInvitationResponse>.Fail(
                StatusCodes.Status500InternalServerError,
                "Password setup failed",
                "Could not finalize account setup. Please try again.");
        }

        if (transaction is not null)
            await transaction.CommitAsync(ct);

        return AuthServiceResult<AcceptInvitationResponse>.Ok(
            new AcceptInvitationResponse("Password set successfully. You may now sign in."));
    }

    private async Task<ApplicationUser?> FindAndValidateInvitedUserAsync(
        string? rawEmail,
        string? token,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawEmail) || string.IsNullOrWhiteSpace(token))
            return null;

        var user = await _users.FindByEmailAsync(rawEmail.Trim());
        if (user is null)
            return null;

        if (!user.IsActive || !user.MustSetPassword || !await _rules.CanSignInAsync(user, ct))
            return null;

        var valid = await _users.VerifyUserTokenAsync(
            user,
            TokenOptions.DefaultProvider,
            AuthTokenPurposes.AccountInvitation,
            token);

        return valid ? user : null;
    }

    private async Task<CurrentUserResponse?> BuildProfileAsync(ApplicationUser user)
    {
        var roles = await _users.GetRolesAsync(user);
        if (roles.Count != 1 || !LoginRoleMapper.TryParseRoleName(roles[0], out var appRole))
            return null;

        if (!LoginRoleMapper.IsValid(appRole, user.OperationsDesignation, user.DriverId))
            return null;

        var alertRole = LoginRoleMapper.ToUserRole(appRole, user.OperationsDesignation);

        return new CurrentUserResponse(
            Id: user.Id,
            Email: user.Email!,
            Role: appRole,
            OperationsDesignation: user.OperationsDesignation,
            DriverId: user.DriverId,
            MustSetPassword: user.MustSetPassword,
            LastLoginAt: user.LastLoginAt,
            EffectiveAlertRole: alertRole);
    }
}
