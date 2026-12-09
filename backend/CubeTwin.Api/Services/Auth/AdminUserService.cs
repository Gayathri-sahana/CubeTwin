using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CubeTwin.Api.Services.Auth;

public sealed class AdminUserService : IAdminUserService
{
    /// <summary>
    /// Transaction-scoped PostgreSQL advisory lock key (shared with AdminBootstrapper) to serialize
    /// active-Administrator count checks against concurrent deactivation or demotion.
    /// </summary>
    private const long AdminLifecycleAdvisoryLockKey = 7243001001L;

    private readonly CubeTwinDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly LoginAccountRules _rules;
    private readonly IHostEnvironment _environment;

    public AdminUserService(
        CubeTwinDbContext db,
        UserManager<ApplicationUser> users,
        LoginAccountRules rules,
        IHostEnvironment environment)
    {
        _db = db;
        _users = users;
        _rules = rules;
        _environment = environment;
    }

    public async Task<PagedResponse<AdminUserSummaryResponse>> GetUsersAsync(
        AdminUserQueryParameters query,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var users = await _db.Users
            .AsNoTracking()
            .Include(u => u.Driver)
            .OrderByDescending(u => u.CreatedAt)
            .ThenBy(u => u.Email)
            .ToListAsync(ct);

        var roleNameById = await _db.Roles
            .AsNoTracking()
            .ToDictionaryAsync(r => r.Id, r => r.Name ?? string.Empty, ct);

        var roleByUserId = await _db.UserRoles
            .AsNoTracking()
            .ToListAsync(ct);

        var appRoleByUserId = new Dictionary<Guid, AppRole>();
        foreach (var ur in roleByUserId)
        {
            if (roleNameById.TryGetValue(ur.RoleId, out var name) &&
                LoginRoleMapper.TryParseRoleName(name, out var parsed))
            {
                appRoleByUserId[ur.UserId] = parsed;
            }
        }

        IEnumerable<AdminUserSummaryResponse> rows = users
            .Where(u => appRoleByUserId.ContainsKey(u.Id))
            .Select(u => new AdminUserSummaryResponse(
                Id: u.Id,
                Email: u.Email!,
                Role: appRoleByUserId[u.Id],
                OperationsDesignation: u.OperationsDesignation,
                DriverId: u.DriverId,
                DriverCode: u.Driver?.DriverCode,
                DriverFullName: u.Driver?.FullName,
                DriverIsActive: u.Driver?.IsActive,
                IsActive: u.IsActive,
                MustSetPassword: u.MustSetPassword,
                EmailConfirmed: u.EmailConfirmed,
                LastLoginAt: u.LastLoginAt,
                CreatedAt: u.CreatedAt));

        if (query.Role.HasValue)
            rows = rows.Where(r => r.Role == query.Role.Value);

        if (query.IsActive.HasValue)
            rows = rows.Where(r => r.IsActive == query.IsActive.Value);

        if (query.PendingInvitation.HasValue)
            rows = rows.Where(r => r.MustSetPassword == query.PendingInvitation.Value);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            rows = rows.Where(r =>
                r.Email.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(r.DriverCode) && r.DriverCode.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(r.DriverFullName) && r.DriverFullName.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        var filtered = rows.ToList();
        var pagedItems = filtered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return new PagedResponse<AdminUserSummaryResponse>
        {
            Items = pagedItems,
            Page = page,
            PageSize = pageSize,
            TotalCount = filtered.Count
        };
    }

    public async Task<AuthServiceResult<AdminUserDetailResponse>> GetUserByIdAsync(
        Guid id,
        CancellationToken ct = default)
    {
        var user = await _db.Users
            .AsNoTracking()
            .Include(u => u.Driver)
            .FirstOrDefaultAsync(u => u.Id == id, ct);

        if (user is null)
            return NotFoundResult<AdminUserDetailResponse>(id);

        var detail = await BuildDetailAsync(user, ct);
        if (detail is null)
        {
            return AuthServiceResult<AdminUserDetailResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Invalid account state",
                "This user account does not have a valid login role configuration.");
        }

        return AuthServiceResult<AdminUserDetailResponse>.Ok(detail);
    }

    public async Task<AuthServiceResult<AdminInvitationResponse>> InviteUserAsync(
        InviteUserRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return AuthServiceResult<AdminInvitationResponse>.Fail(
                StatusCodes.Status400BadRequest,
                "Invalid email",
                "Email is required.",
                ["Email is required."]);
        }

        var email = request.Email.Trim();

        // Pure combination check before opening a transaction.
        var comboError = LoginRoleMapper.Validate(request.Role, request.OperationsDesignation, request.DriverId);
        if (comboError is not null)
        {
            return AuthServiceResult<AdminInvitationResponse>.Fail(
                StatusCodes.Status400BadRequest, "Invalid account settings", comboError);
        }

        // EnsureRolesAsync must run outside any open PostgreSQL transaction.
        await _rules.EnsureRolesAsync();

        var ownsTransaction = _db.Database.IsRelational() && _db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await _db.Database.BeginTransactionAsync(ct) : null;

        if (request.Role == AppRole.Driver && request.DriverId.HasValue && _db.Database.IsRelational())
        {
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM drivers WHERE \"Id\" = {request.DriverId.Value} FOR UPDATE", ct);
        }

        // Validate driver existence, active status, and uniqueness AFTER acquiring the row lock
        // so a concurrent fleet driver deactivation cannot slip through.
        var validationError = await _rules.ValidateAsync(
            request.Role, request.OperationsDesignation, request.DriverId, existingUserId: null, ct);
        if (validationError is not null)
        {
            var status = validationError.Contains("already has a login", StringComparison.OrdinalIgnoreCase)
                ? StatusCodes.Status409Conflict
                : StatusCodes.Status400BadRequest;
            return AuthServiceResult<AdminInvitationResponse>.Fail(status, "Invalid account settings", validationError);
        }

        if (await _users.FindByEmailAsync(email) is not null)
        {
            return AuthServiceResult<AdminInvitationResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Duplicate email",
                "A login account with this email address already exists.");
        }

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = false,
            IsActive = true,
            MustSetPassword = true,
            OperationsDesignation = request.OperationsDesignation,
            DriverId = request.DriverId,
            CreatedAt = DateTimeOffset.UtcNow
        };

        try
        {
            var created = await _users.CreateAsync(user);
            if (!created.Succeeded)
            {
                return MapIdentityFailure<AdminInvitationResponse>("Could not create login account", created);
            }

            var roleResult = await _rules.SetSingleRoleAsync(user, request.Role);
            if (!roleResult.Succeeded)
            {
                return MapIdentityFailure<AdminInvitationResponse>("Could not assign login role", roleResult);
            }

            if (transaction is not null)
                await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (LoginAccountRules.IsUniqueViolation(ex))
        {
            return AuthServiceResult<AdminInvitationResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Account conflict",
                "A login account with this email address or linked fleet driver already exists.");
        }

        var token = await _users.GenerateUserTokenAsync(
            user, TokenOptions.DefaultProvider, AuthTokenPurposes.AccountInvitation);

        var detail = await BuildDetailAsync(user, ct);
        var inviteUrl = BuildDevelopmentInvitationUrl(user.Email!, token);
        var expiresAt = DateTimeOffset.UtcNow.Add(IdentityAuthConfiguration.InvitationTokenLifespan);

        return new AuthServiceResult<AdminInvitationResponse>(
            Succeeded: true,
            StatusCode: StatusCodes.Status201Created,
            Data: new AdminInvitationResponse(detail!, inviteUrl, expiresAt));
    }

    public async Task<AuthServiceResult<AdminInvitationResponse>> ResendInvitationAsync(
        Guid userId,
        CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null)
            return NotFoundResult<AdminInvitationResponse>(userId);

        if (!user.MustSetPassword)
        {
            return AuthServiceResult<AdminInvitationResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Invitation already accepted",
                "Cannot resend an invitation for an account that has already set a password.");
        }

        if (!user.IsActive)
        {
            return AuthServiceResult<AdminInvitationResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Account inactive",
                "Cannot resend an invitation for an inactive account. Activate the account first.");
        }

        if (!await _rules.CanSignInAsync(user, ct))
        {
            return AuthServiceResult<AdminInvitationResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Driver inactive",
                "Cannot resend an invitation while the linked fleet driver is inactive or missing.");
        }

        // Rotating SecurityStamp invalidates all previously issued invitation tokens.
        var stampResult = await _users.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            return MapIdentityFailure<AdminInvitationResponse>("Could not rotate invitation token", stampResult);
        }

        var token = await _users.GenerateUserTokenAsync(
            user, TokenOptions.DefaultProvider, AuthTokenPurposes.AccountInvitation);

        var detail = await BuildDetailAsync(user, ct);
        var inviteUrl = BuildDevelopmentInvitationUrl(user.Email!, token);
        var expiresAt = DateTimeOffset.UtcNow.Add(IdentityAuthConfiguration.InvitationTokenLifespan);

        return AuthServiceResult<AdminInvitationResponse>.Ok(
            new AdminInvitationResponse(detail!, inviteUrl, expiresAt));
    }

    public async Task<AuthServiceResult<AdminUserDetailResponse>> RevokeInvitationAsync(
        Guid userId,
        Guid actorUserId,
        CancellationToken ct = default)
    {
        if (userId == actorUserId)
        {
            return AuthServiceResult<AdminUserDetailResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Self-revocation denied",
                "You cannot revoke your own account.");
        }

        var ownsTransaction = _db.Database.IsRelational() && _db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await _db.Database.BeginTransactionAsync(ct) : null;

        // Acquire the Administrator lifecycle advisory lock before loading the user so state is fresh.
        await AcquireAdminLifecycleLockIfPostgresAsync(ct);

        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null)
            return NotFoundResult<AdminUserDetailResponse>(userId);

        // Only pending invitations (MustSetPassword == true) can be revoked here; such accounts
        // cannot sign in and therefore never count as a usable active Administrator.
        if (!user.MustSetPassword)
        {
            return AuthServiceResult<AdminUserDetailResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Not a pending invitation",
                "Only pending invitations that have not yet set a password can be revoked.");
        }

        user.IsActive = false;
        var updated = await _users.UpdateAsync(user);
        if (!updated.Succeeded)
            return MapIdentityFailure<AdminUserDetailResponse>("Could not revoke invitation", updated);

        // Rotating SecurityStamp invalidates any outstanding invitation token immediately.
        var stampResult = await _users.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
            return MapIdentityFailure<AdminUserDetailResponse>("Could not invalidate invitation token", stampResult);

        if (transaction is not null)
            await transaction.CommitAsync(ct);

        var detail = await BuildDetailAsync(user, ct);
        return AuthServiceResult<AdminUserDetailResponse>.Ok(detail!);
    }

    public async Task<AuthServiceResult<AdminUserDetailResponse>> UpdateUserAsync(
        Guid userId,
        UpdateUserAccountRequest request,
        Guid actorUserId,
        CancellationToken ct = default)
    {
        // Pure combination check before opening a transaction.
        var comboError = LoginRoleMapper.Validate(request.Role, request.OperationsDesignation, request.DriverId);
        if (comboError is not null)
        {
            return AuthServiceResult<AdminUserDetailResponse>.Fail(
                StatusCodes.Status400BadRequest, "Invalid account settings", comboError);
        }

        // EnsureRolesAsync must run outside any open PostgreSQL transaction.
        await _rules.EnsureRolesAsync();

        var ownsTransaction = _db.Database.IsRelational() && _db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await _db.Database.BeginTransactionAsync(ct) : null;

        // Acquire the Administrator lifecycle advisory lock BEFORE loading the target user so role,
        // active-status, and last-usable-Administrator checks always read fresh committed state.
        await AcquireAdminLifecycleLockIfPostgresAsync(ct);

        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null)
            return NotFoundResult<AdminUserDetailResponse>(userId);

        var wasAdmin = await _users.IsInRoleAsync(user, nameof(AppRole.Administrator));
        var isDemotingAdmin = wasAdmin && request.Role != AppRole.Administrator;

        if (isDemotingAdmin)
        {
            if (user.Id == actorUserId)
            {
                return AuthServiceResult<AdminUserDetailResponse>.Fail(
                    StatusCodes.Status409Conflict,
                    "Self-demotion denied",
                    "An Administrator cannot demote their own account.");
            }

            if (user.IsActive && !user.MustSetPassword && await CountActiveUsableAdminsAsync(ct) <= 1)
            {
                return AuthServiceResult<AdminUserDetailResponse>.Fail(
                    StatusCodes.Status409Conflict,
                    "Last active Administrator",
                    "Cannot demote the last active Administrator.");
            }
        }

        if (request.Role == AppRole.Driver && request.DriverId.HasValue && _db.Database.IsRelational())
        {
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM drivers WHERE \"Id\" = {request.DriverId.Value} FOR UPDATE", ct);
        }

        // Validate driver existence, active status, and uniqueness AFTER acquiring the row lock
        // so a concurrent fleet driver deactivation cannot slip through.
        var validationError = await _rules.ValidateAsync(
            request.Role, request.OperationsDesignation, request.DriverId, existingUserId: user.Id, ct);
        if (validationError is not null)
        {
            var status = validationError.Contains("already has a login", StringComparison.OrdinalIgnoreCase)
                ? StatusCodes.Status409Conflict
                : StatusCodes.Status400BadRequest;
            return AuthServiceResult<AdminUserDetailResponse>.Fail(status, "Invalid account settings", validationError);
        }

        var designationChanged = user.OperationsDesignation != request.OperationsDesignation;
        var driverLinkChanged = user.DriverId != request.DriverId;

        try
        {
            if (request.Email is not null)
            {
                var emailResult = await _rules.UpdateEmailAsync(user, request.Email);
                if (!emailResult.Succeeded)
                    return MapIdentityFailure<AdminUserDetailResponse>("Could not update email", emailResult);
            }

            if (designationChanged || driverLinkChanged)
            {
                user.OperationsDesignation = request.OperationsDesignation;
                user.DriverId = request.DriverId;

                var updated = await _users.UpdateAsync(user);
                if (!updated.Succeeded)
                    return MapIdentityFailure<AdminUserDetailResponse>("Could not update user account", updated);
            }

            var roleChanged = !await _users.IsInRoleAsync(user, request.Role.ToString());
            var roleResult = await _rules.SetSingleRoleAsync(user, request.Role);
            if (!roleResult.Succeeded)
                return MapIdentityFailure<AdminUserDetailResponse>("Could not update login role", roleResult);

            // SetSingleRoleAsync already rotates SecurityStamp when role changes; also rotate when
            // designation or DriverId changed while role stayed the same.
            if (!roleChanged && (designationChanged || driverLinkChanged))
            {
                var stampResult = await _users.UpdateSecurityStampAsync(user);
                if (!stampResult.Succeeded)
                    return MapIdentityFailure<AdminUserDetailResponse>("Could not rotate security stamp", stampResult);
            }

            if (transaction is not null)
                await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (LoginAccountRules.IsUniqueViolation(ex))
        {
            return AuthServiceResult<AdminUserDetailResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Account conflict",
                "Another login account already uses this email address or linked fleet driver.");
        }

        var detail = await BuildDetailAsync(user, ct);
        return AuthServiceResult<AdminUserDetailResponse>.Ok(detail!);
    }

    public async Task<AuthServiceResult<AdminUserDetailResponse>> ActivateUserAsync(
        Guid userId,
        CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null)
            return NotFoundResult<AdminUserDetailResponse>(userId);

        var isDriver = await _users.IsInRoleAsync(user, nameof(AppRole.Driver));
        if (isDriver || user.DriverId.HasValue)
        {
            if (!user.DriverId.HasValue)
            {
                return AuthServiceResult<AdminUserDetailResponse>.Fail(
                    StatusCodes.Status409Conflict,
                    "Missing driver link",
                    "Cannot activate a Driver account that is not linked to an active fleet driver.");
            }

            var driverActive = await _db.Drivers
                .AsNoTracking()
                .AnyAsync(d => d.Id == user.DriverId.Value && d.IsActive, ct);
            if (!driverActive)
            {
                return AuthServiceResult<AdminUserDetailResponse>.Fail(
                    StatusCodes.Status409Conflict,
                    "Linked driver inactive",
                    "Cannot activate a Driver account while its linked fleet driver is inactive or missing.");
            }
        }

        // Preserve MustSetPassword: activating a pending account must never bypass password setup.
        if (!user.IsActive)
        {
            user.IsActive = true;
            var updated = await _users.UpdateAsync(user);
            if (!updated.Succeeded)
                return MapIdentityFailure<AdminUserDetailResponse>("Could not activate account", updated);
        }

        var detail = await BuildDetailAsync(user, ct);
        return AuthServiceResult<AdminUserDetailResponse>.Ok(detail!);
    }

    public async Task<AuthServiceResult<AdminUserDetailResponse>> DeactivateUserAsync(
        Guid userId,
        Guid actorUserId,
        CancellationToken ct = default)
    {
        if (userId == actorUserId)
        {
            return AuthServiceResult<AdminUserDetailResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Self-deactivation denied",
                "An Administrator cannot deactivate their own account.");
        }

        var ownsTransaction = _db.Database.IsRelational() && _db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await _db.Database.BeginTransactionAsync(ct) : null;

        // Acquire the Administrator lifecycle advisory lock BEFORE loading the target user so
        // active-status, role, and last-usable-Administrator checks always read fresh committed state.
        await AcquireAdminLifecycleLockIfPostgresAsync(ct);

        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null)
            return NotFoundResult<AdminUserDetailResponse>(userId);

        var isAdmin = await _users.IsInRoleAsync(user, nameof(AppRole.Administrator));
        if (isAdmin && user.IsActive && !user.MustSetPassword && await CountActiveUsableAdminsAsync(ct) <= 1)
        {
            return AuthServiceResult<AdminUserDetailResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Last active Administrator",
                "Cannot deactivate the last active Administrator.");
        }

        if (user.IsActive)
        {
            user.IsActive = false;
            var updated = await _users.UpdateAsync(user);
            if (!updated.Succeeded)
                return MapIdentityFailure<AdminUserDetailResponse>("Could not deactivate account", updated);

            var stampResult = await _users.UpdateSecurityStampAsync(user);
            if (!stampResult.Succeeded)
                return MapIdentityFailure<AdminUserDetailResponse>("Could not rotate security stamp", stampResult);
        }

        if (transaction is not null)
            await transaction.CommitAsync(ct);

        var detail = await BuildDetailAsync(user, ct);
        return AuthServiceResult<AdminUserDetailResponse>.Ok(detail!);
    }

    private async Task AcquireAdminLifecycleLockIfPostgresAsync(CancellationToken ct)
    {
        if (_db.Database.IsNpgsql() && _db.Database.CurrentTransaction is not null)
        {
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock({AdminLifecycleAdvisoryLockKey})", ct);
        }
    }

    private async Task<int> CountActiveUsableAdminsAsync(CancellationToken ct)
    {
        var admins = await _users.GetUsersInRoleAsync(nameof(AppRole.Administrator));
        return admins.Count(a => a.IsActive && !a.MustSetPassword);
    }

    private string? BuildDevelopmentInvitationUrl(string email, string token)
    {
        if (!_environment.IsDevelopment())
            return null;

        // URL fragment (#...) prevents the token from being sent in HTTP GET requests or server logs.
        return $"/accept-invite#email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(token)}";
    }

    private async Task<AdminUserDetailResponse?> BuildDetailAsync(ApplicationUser user, CancellationToken ct)
    {
        var roles = await _users.GetRolesAsync(user);
        if (roles.Count != 1 || !LoginRoleMapper.TryParseRoleName(roles[0], out var appRole))
            return null;

        if (!LoginRoleMapper.IsValid(appRole, user.OperationsDesignation, user.DriverId))
            return null;

        Driver? driver = user.Driver;
        if (driver is null && user.DriverId.HasValue)
        {
            driver = await _db.Drivers
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == user.DriverId.Value, ct);
        }

        var isLockedOut = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;

        return new AdminUserDetailResponse(
            Id: user.Id,
            Email: user.Email!,
            Role: appRole,
            OperationsDesignation: user.OperationsDesignation,
            DriverId: user.DriverId,
            DriverCode: driver?.DriverCode,
            DriverFullName: driver?.FullName,
            DriverIsActive: driver?.IsActive,
            IsActive: user.IsActive,
            MustSetPassword: user.MustSetPassword,
            EmailConfirmed: user.EmailConfirmed,
            IsLockedOut: isLockedOut,
            LockoutEnd: user.LockoutEnd,
            LastLoginAt: user.LastLoginAt,
            CreatedAt: user.CreatedAt,
            EffectiveAlertRole: LoginRoleMapper.ToUserRole(appRole, user.OperationsDesignation));
    }

    private static AuthServiceResult<T> NotFoundResult<T>(Guid id) =>
        AuthServiceResult<T>.Fail(
            StatusCodes.Status404NotFound,
            "User not found",
            $"No login account with id '{id}' exists.");

    private static AuthServiceResult<T> MapIdentityFailure<T>(string title, IdentityResult result)
    {
        var errors = result.Errors.Select(e => e.Description).ToArray();
        var isDuplicate = result.Errors.Any(e =>
            e.Code is "DuplicateEmail" or "DuplicateUserName");

        return AuthServiceResult<T>.Fail(
            isDuplicate ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest,
            title,
            string.Join(" ", errors),
            isDuplicate ? null : errors);
    }
}
