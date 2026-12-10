using CubeTwin.Api.Data;
using CubeTwin.Api.Models.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CubeTwin.Api.Services.Auth;

/// <summary>
/// Application rules for login accounts: valid role/designation/driver combinations,
/// an existing, active and unclaimed fleet driver for Driver accounts, and exactly one login role per user.
/// </summary>
public class LoginAccountRules
{
    private const string PostgresUniqueViolation = "23505";

    private readonly CubeTwinDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly RoleManager<ApplicationRole> _roles;

    public LoginAccountRules(
        CubeTwinDbContext db,
        UserManager<ApplicationUser> users,
        RoleManager<ApplicationRole> roles)
    {
        _db = db;
        _users = users;
        _roles = roles;
    }

    /// <summary>
    /// Creates the three Identity roles if they do not exist yet. Idempotent and safe when another
    /// process creates the same role concurrently (the unique violation is accepted only if the role now exists).
    /// Must not be called inside an open PostgreSQL transaction: a unique violation would abort it.
    /// </summary>
    public async Task EnsureRolesAsync()
    {
        foreach (var name in Enum.GetNames<AppRole>())
        {
            if (await _roles.RoleExistsAsync(name)) continue;

            try
            {
                var result = await CreateRoleAsync(name);
                if (!result.Succeeded && !await _roles.RoleExistsAsync(name))
                    throw new InvalidOperationException($"Could not create role '{name}'.");
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                // Another process won the race. Forget our failed insert, then confirm the role exists.
                DetachFailedRoles();
                if (!await _roles.RoleExistsAsync(name))
                    throw new InvalidOperationException($"Could not create role '{name}'.", ex);
            }
        }
    }

    protected virtual Task<IdentityResult> CreateRoleAsync(string name) =>
        _roles.CreateAsync(new ApplicationRole(name));

    public static bool IsUniqueViolation(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is PostgresException { SqlState: PostgresUniqueViolation }) return true;
        }
        return false;
    }

    private void DetachFailedRoles()
    {
        foreach (var entry in _db.ChangeTracker.Entries<ApplicationRole>()
                     .Where(e => e.State == EntityState.Added).ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    /// <summary>
    /// Returns null when the account settings are valid, otherwise a readable error.
    /// For a Driver account the driver must exist, be active, and not be linked to another login.
    /// </summary>
    public async Task<string?> ValidateAsync(
        AppRole role,
        OperationsDesignation? designation,
        Guid? driverId,
        Guid? existingUserId = null,
        CancellationToken ct = default)
    {
        var error = LoginRoleMapper.Validate(role, designation, driverId);
        if (error is not null) return error;

        if (role == AppRole.Driver)
        {
            var id = driverId!.Value;
            var driver = await _db.Drivers.AsNoTracking()
                .Where(d => d.Id == id)
                .Select(d => new { d.IsActive })
                .FirstOrDefaultAsync(ct);

            if (driver is null)
                return "The linked driver does not exist in the fleet driver records.";
            if (!driver.IsActive)
                return "The linked driver is inactive. A login cannot be created for an inactive driver.";

            var linked = await _db.Users.AnyAsync(
                u => u.DriverId == id && (existingUserId == null || u.Id != existingUserId), ct);
            if (linked)
                return "This driver already has a login account.";
        }

        return null;
    }

    /// <summary>
    /// Whether an account may sign in: the account must be active and, for a Driver account
    /// (whether identified by the <see cref="AppRole.Driver"/> role or a linked <see cref="ApplicationUser.DriverId"/>),
    /// the account must have a non-null <see cref="ApplicationUser.DriverId"/> referencing an existing,
    /// active fleet driver. The future sign-in flow must call this.
    /// </summary>
    public async Task<bool> CanSignInAsync(ApplicationUser user, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (!user.IsActive) return false;

        var isDriverRole = await _users.IsInRoleAsync(user, AppRole.Driver.ToString());
        if (isDriverRole && user.DriverId is null)
            return false;

        if (user.DriverId is null) return true;

        var id = user.DriverId.Value;
        return await _db.Drivers.AsNoTracking().AnyAsync(d => d.Id == id && d.IsActive, ct);
    }

    /// <summary>
    /// Updates an account's login <see cref="ApplicationUser.Email"/> and <see cref="ApplicationUser.UserName"/>
    /// together in a single <see cref="UserManager{TUser}.UpdateAsync"/> call so the PostgreSQL
    /// <c>CK_users_Email_Is_UserName</c> constraint (<c>"UserName" = "Email" AND "NormalizedUserName" = "NormalizedEmail"</c>)
    /// is always satisfied, email validation and uniqueness remain enforced, and <see cref="ApplicationUser.SecurityStamp"/>
    /// is rotated atomically when the email changes.
    /// <para>
    /// IMPORTANT: Do NOT call <see cref="UserManager{TUser}.SetEmailAsync"/>,
    /// <see cref="UserManager{TUser}.ChangeEmailAsync"/>, or <see cref="UserManager{TUser}.SetUserNameAsync"/>
    /// directly while <c>CK_users_Email_Is_UserName</c> is in place. Those Identity methods persist only one
    /// pair of columns per <c>SaveChanges</c> call and will fail on PostgreSQL with a CHECK constraint violation (23514).
    /// </para>
    /// <para>
    /// Future email-change confirmation flow: generate a token with
    /// <see cref="UserManager{TUser}.GenerateChangeEmailTokenAsync"/>, verify it with
    /// <c>UserManager.VerifyUserTokenAsync(user, _users.Options.Tokens.ChangeEmailTokenProvider, UserManager.GetChangeEmailTokenPurpose(newEmail), token)</c>,
    /// and only if verification succeeds call this method with <paramref name="emailConfirmed"/> set to <c>true</c>.
    /// </para>
    /// </summary>
    public async Task<IdentityResult> UpdateEmailAsync(
        ApplicationUser user,
        string newEmail,
        bool? emailConfirmed = null)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (string.IsNullOrWhiteSpace(newEmail))
        {
            return IdentityResult.Failed(new IdentityError
            {
                Code = "InvalidEmail",
                Description = "Email is required."
            });
        }

        var trimmed = newEmail.Trim();
        var emailChanged = !string.Equals(user.Email, trimmed, StringComparison.Ordinal)
            || !string.Equals(user.UserName, trimmed, StringComparison.Ordinal);

        var targetEmailConfirmed = emailConfirmed ?? (emailChanged ? false : user.EmailConfirmed);

        if (!emailChanged && user.EmailConfirmed == targetEmailConfirmed)
            return IdentityResult.Success;

        var previousEmail = user.Email;
        var previousUserName = user.UserName;
        var previousNormalizedEmail = user.NormalizedEmail;
        var previousNormalizedUserName = user.NormalizedUserName;
        var previousEmailConfirmed = user.EmailConfirmed;

        var ownsTransaction = _db.Database.IsRelational() && _db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await _db.Database.BeginTransactionAsync() : null;

        user.Email = trimmed;
        user.UserName = trimmed;
        user.EmailConfirmed = targetEmailConfirmed;

        var updated = await _users.UpdateAsync(user);
        if (!updated.Succeeded)
        {
            user.Email = previousEmail;
            user.UserName = previousUserName;
            user.NormalizedEmail = previousNormalizedEmail;
            user.NormalizedUserName = previousNormalizedUserName;
            user.EmailConfirmed = previousEmailConfirmed;
            return updated;
        }

        if (emailChanged)
        {
            var stamp = await _users.UpdateSecurityStampAsync(user);
            if (!stamp.Succeeded)
            {
                user.Email = previousEmail;
                user.UserName = previousUserName;
                user.NormalizedEmail = previousNormalizedEmail;
                user.NormalizedUserName = previousNormalizedUserName;
                user.EmailConfirmed = previousEmailConfirmed;
                return stamp;
            }
        }

        if (transaction is not null) await transaction.CommitAsync();
        return IdentityResult.Success;
    }

    /// <summary>
    /// Gives the user exactly one login role, removing any other roles. Removal and addition are
    /// atomic, the SecurityStamp is rotated only when the role actually changes, and calling it
    /// again with the same role is a no-op.
    /// </summary>
    public virtual async Task<IdentityResult> SetSingleRoleAsync(ApplicationUser user, AppRole role)
    {
        if (!Enum.IsDefined(role))
            return IdentityResult.Failed(new IdentityError { Code = "InvalidRole", Description = "Login role is not valid." });

        var target = role.ToString();

        // Join an ambient transaction (e.g. the bootstrap) or start our own.
        var ownsTransaction = _db.Database.IsRelational() && _db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await _db.Database.BeginTransactionAsync() : null;

        var current = await _users.GetRolesAsync(user);
        var alreadyHasTarget = current.Any(r => string.Equals(r, target, StringComparison.OrdinalIgnoreCase));
        var toRemove = current.Where(r => !string.Equals(r, target, StringComparison.OrdinalIgnoreCase)).ToList();

        if (alreadyHasTarget && toRemove.Count == 0)
            return IdentityResult.Success;

        if (toRemove.Count > 0)
        {
            var removed = await _users.RemoveFromRolesAsync(user, toRemove);
            if (!removed.Succeeded) return removed; // transaction disposed => rolled back
        }

        if (!alreadyHasTarget)
        {
            var added = await _users.AddToRoleAsync(user, target);
            if (!added.Succeeded) return added;
        }

        var stamp = await _users.UpdateSecurityStampAsync(user);
        if (!stamp.Succeeded) return stamp;

        if (transaction is not null) await transaction.CommitAsync();
        return IdentityResult.Success;
    }
}
