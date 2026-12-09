using CubeTwin.Api.Data;
using CubeTwin.Api.Models.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CubeTwin.Api.Services.Auth;

public record BootstrapResult(bool Succeeded, string Message);

/// <summary>
/// One-time creation of the first Administrator. It only runs when explicitly started with
/// <c>dotnet run -- --bootstrap-admin</c>, never during normal startup, and there is no endpoint.
/// Credentials come from configuration (user secrets or environment variables):
///   Bootstrap:AdminEmail    (env: Bootstrap__AdminEmail)
///   Bootstrap:AdminPassword (env: Bootstrap__AdminPassword)
/// Nothing is hardcoded and the password is never logged or printed.
/// </summary>
public class AdminBootstrapper
{
    public const string CommandLineFlag = "--bootstrap-admin";
    public const string EmailKey = "Bootstrap:AdminEmail";
    public const string PasswordKey = "Bootstrap:AdminPassword";
    /// <summary>Arbitrary constant key for the PostgreSQL advisory lock that serializes bootstraps.</summary>
    private const long AdvisoryLockKey = 7243001001L;

    private readonly CubeTwinDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly LoginAccountRules _rules;

    public AdminBootstrapper(
        CubeTwinDbContext db,
        UserManager<ApplicationUser> users,
        LoginAccountRules rules)
    {
        _db = db;
        _users = users;
        _rules = rules;
    }

    public async Task<BootstrapResult> CreateFirstAdministratorAsync(
        string? email, string? password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return new BootstrapResult(false,
                $"Set {EmailKey} and {PasswordKey} (user secrets or environment variables) before running the bootstrap.");
        }

        email = email.Trim();

        await _rules.EnsureRolesAsync();

        var adminRoleName = AppRole.Administrator.ToString();

        var error = LoginRoleMapper.Validate(AppRole.Administrator, null, null);
        if (error is not null) return new BootstrapResult(false, error);

        // Everything below runs in one transaction. On PostgreSQL a transaction-scoped advisory lock
        // serializes concurrent bootstrap runs, so the "no active Administrator" check and the insert
        // cannot interleave with another run. The lock is released on commit or rollback.
        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(ct)
            : null;

        if (transaction is not null && _db.Database.IsNpgsql())
        {
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock({AdvisoryLockKey})", ct);
        }

        var admins = await _users.GetUsersInRoleAsync(adminRoleName);
        if (admins.Any(a => a.IsActive))
        {
            return new BootstrapResult(false,
                "An active Administrator already exists. Bootstrap refused; manage accounts through the Administrator.");
        }

        if (await _users.FindByEmailAsync(email) is not null)
        {
            return new BootstrapResult(false, "An account with this email already exists. Bootstrap refused.");
        }

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            IsActive = true,
            MustSetPassword = false, // the Administrator chose this password through secure configuration
            CreatedAt = DateTimeOffset.UtcNow
        };

        var created = await _users.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            // Identity error descriptions never contain the submitted password.
            return new BootstrapResult(false,
                "Could not create the Administrator: " + string.Join(" ", created.Errors.Select(e => e.Description)));
        }

        var roleResult = await _rules.SetSingleRoleAsync(user, AppRole.Administrator);
        if (!roleResult.Succeeded)
        {
            return new BootstrapResult(false,
                "Could not assign the Administrator role: " + string.Join(" ", roleResult.Errors.Select(e => e.Description)));
        }

        if (transaction is not null) await transaction.CommitAsync(ct);

        return new BootstrapResult(true, $"First Administrator created for {email}.");
    }

    /// <summary>Entry point for <c>--bootstrap-admin</c>. Returns a process exit code.</summary>
    public static async Task<int> RunFromCommandLineAsync(IServiceProvider services, IConfiguration config)
    {
        using var scope = services.CreateScope();
        var bootstrapper = scope.ServiceProvider.GetRequiredService<AdminBootstrapper>();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<AdminBootstrapper>>();

        try
        {
            var result = await bootstrapper.CreateFirstAdministratorAsync(
                config[EmailKey], config[PasswordKey]);

            if (result.Succeeded) logger.LogInformation("{Message}", result.Message);
            else logger.LogError("{Message}", result.Message);

            return result.Succeeded ? 0 : 1;
        }
        catch (Exception ex)
        {
            // Only the exception type is logged: connection strings and credentials must not leak.
            logger.LogError("Bootstrap failed ({ExceptionType}). Check the database connection and that migrations are applied.",
                ex.GetType().Name);
            return 2;
        }
    }
}
