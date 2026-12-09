using CubeTwin.Api.Data;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace CubeTwin.Api.Tests;

// NOTE: these tests use the EF InMemory provider. They verify application logic only and are NOT
// evidence that PostgreSQL defaults, constraints or indexes work. See PostgresAuthSchemaTests.

public class RoleNameParsingTests
{
    [Theory]
    [InlineData("Administrator", AppRole.Administrator)]
    [InlineData("OperationsStaff", AppRole.OperationsStaff)]
    [InlineData("Driver", AppRole.Driver)]
    public void AcceptsExactNames(string name, AppRole expected)
    {
        Assert.True(LoginRoleMapper.TryParseRoleName(name, out var role));
        Assert.Equal(expected, role);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("99")]
    [InlineData("-1")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData(" Driver")]
    [InlineData("Driver ")]
    [InlineData("driver")]
    [InlineData("Administrator,Driver")]
    [InlineData(null)]
    public void RejectsNumericWhitespaceEmptyAndInexactNames(string? name)
    {
        Assert.False(LoginRoleMapper.TryParseRoleName(name, out _));
    }
}

public class IdentitySecuritySettingsTests
{
    [Fact]
    public void PasswordAndLockoutSettings_AreAsRequired()
    {
        var o = new IdentityOptions();
        IdentitySecuritySettings.Apply(o);
        Assert.Equal(12, o.Password.RequiredLength);
        Assert.Equal(4, o.Password.RequiredUniqueChars);
        Assert.Equal(5, o.Lockout.MaxFailedAccessAttempts);
        Assert.Equal(TimeSpan.FromMinutes(15), o.Lockout.DefaultLockoutTimeSpan);
        Assert.True(o.User.RequireUniqueEmail);
    }

    [Theory]
    [InlineData("o'brien@example.test")]
    [InlineData("first.last+tag@example.test")]
    [InlineData("a!b#c%d@example.test")]
    public async Task LegitimateEmailAddresses_AreAcceptedAsUserNames(string email)
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var result = await users.CreateAsync(
            new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email }, AuthTestHost.StrongPassword);

        Assert.True(result.Succeeded, string.Join(";", result.Errors.Select(e => e.Description)));
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("@example.test")]
    [InlineData("user@")]
    [InlineData("a b@example.test")]
    [InlineData("a@@b.test")]
    public async Task InvalidEmailAddresses_AreRejected(string email)
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var result = await users.CreateAsync(
            new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email }, AuthTestHost.StrongPassword);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, e => e.Code == "InvalidEmail");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    public async Task EmptyAndWhitespaceEmailAddresses_AreRejected(string email)
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var result = await users.CreateAsync(
            new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email }, AuthTestHost.StrongPassword);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, e => e.Code is "InvalidEmail" or "InvalidUserName");
    }
}

internal static class AuthTestHost
{
    public const string StrongPassword = "Test-Only-Passw0rd-123!";

    public static ServiceProvider Build()
    {
        var dbName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<CubeTwinDbContext>(o => o.UseInMemoryDatabase(dbName));
        services
            .AddIdentityCore<ApplicationUser>(IdentitySecuritySettings.Apply)
            .AddRoles<ApplicationRole>()
            .AddUserValidator<EmailAsUserNameValidator>()
            .AddEntityFrameworkStores<CubeTwinDbContext>();
        services.AddScoped<LoginAccountRules>();
        services.AddScoped<AdminBootstrapper>();
        return services.BuildServiceProvider();
    }
}

public class AuthPersistenceAndRulesTests
{
    private static async Task<ApplicationUser> CreateUser(IServiceScope scope, string email, bool active = true, bool mustSet = true)
    {
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(), UserName = email, Email = email,
            IsActive = active, MustSetPassword = mustSet
        };
        var result = await users.CreateAsync(user, AuthTestHost.StrongPassword);
        Assert.True(result.Succeeded);
        return user;
    }

    [Fact]
    public async Task ExplicitFalseValues_ArePersisted()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var user = await CreateUser(scope, "false@example.test", active: false, mustSet: false);

        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        db.ChangeTracker.Clear();
        var loaded = await db.Users.SingleAsync(u => u.Id == user.Id);
        Assert.False(loaded.IsActive);
        Assert.False(loaded.MustSetPassword);
    }

    [Fact]
    public async Task NewUsers_DefaultToActiveAndMustSetPassword()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var user = await CreateUser(scope, "default@example.test");
        Assert.True(user.IsActive);
        Assert.True(user.MustSetPassword);
    }

    [Fact]
    public void Model_HasNoDatabaseDefault_ForBooleanFlags()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var entity = db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model.FindEntityType(typeof(ApplicationUser))!;
        foreach (var name in new[] { nameof(ApplicationUser.IsActive), nameof(ApplicationUser.MustSetPassword) })
        {
            var p = entity.FindProperty(name)!;
            Assert.NotEqual((object)true, p.GetDefaultValue());
            Assert.Null(p.GetDefaultValueSql());
            Assert.False(p.IsNullable);
            Assert.Equal(Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never, p.ValueGenerated);
        }
    }

    [Theory]
    [InlineData(99)]
    [InlineData(-1)]
    public async Task SetSingleRole_RejectsUndefinedEnumValues(int raw)
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        await rules.EnsureRolesAsync();
        var user = await CreateUser(scope, "role@example.test");

        var result = await rules.SetSingleRoleAsync(user, (AppRole)raw);

        Assert.False(result.Succeeded);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Empty(await users.GetRolesAsync(user));
    }

    [Fact]
    public async Task SetSingleRole_IsIdempotent_AndOnlyRotatesSecurityStampOnRealChange()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await rules.EnsureRolesAsync();
        var user = await CreateUser(scope, "idem@example.test");

        var stamp0 = user.SecurityStamp;
        Assert.True((await rules.SetSingleRoleAsync(user, AppRole.OperationsStaff)).Succeeded);
        var stamp1 = user.SecurityStamp;
        Assert.NotEqual(stamp0, stamp1);

        Assert.True((await rules.SetSingleRoleAsync(user, AppRole.OperationsStaff)).Succeeded);
        Assert.Equal(stamp1, user.SecurityStamp);
        Assert.Equal(new[] { "OperationsStaff" }, (await users.GetRolesAsync(user)).ToArray());

        Assert.True((await rules.SetSingleRoleAsync(user, AppRole.Driver)).Succeeded);
        Assert.NotEqual(stamp1, user.SecurityStamp);
        Assert.Equal(new[] { "Driver" }, (await users.GetRolesAsync(user)).ToArray());
    }

    [Fact]
    public async Task SetSingleRole_ComparesRoleNamesCaseInsensitively()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var user = await CreateUser(scope, "case@example.test");

        // A legacy role row stored with different casing must be recognised as the target role.
        var role = new ApplicationRole("driver") { NormalizedName = "DRIVER" };
        db.Roles.Add(role);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = role.Id });
        await db.SaveChangesAsync();
        var stamp = user.SecurityStamp;

        var result = await rules.SetSingleRoleAsync(user, AppRole.Driver);

        Assert.True(result.Succeeded);
        Assert.Equal(stamp, user.SecurityStamp);
        Assert.Single(await users.GetRolesAsync(user));
    }

    private static Driver SeedDriver(CubeTwinDbContext db, bool active)
    {
        var d = new Driver { Id = Guid.NewGuid(), DriverCode = "DRV-" + Guid.NewGuid().ToString("N")[..6], FullName = "Test", IsActive = active };
        db.Drivers.Add(d);
        db.SaveChanges();
        return d;
    }

    [Fact]
    public async Task Validate_RejectsLinkingAnInactiveDriver_AndAcceptsAnActiveOne()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var inactive = SeedDriver(db, active: false);
        var active = SeedDriver(db, active: true);

        Assert.NotNull(await rules.ValidateAsync(AppRole.Driver, null, inactive.Id));
        Assert.Null(await rules.ValidateAsync(AppRole.Driver, null, active.Id));
    }

    [Fact]
    public async Task CanSignIn_RejectsInactiveAccountsAndInactiveLinkedDrivers()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var driver = SeedDriver(db, active: true);

        var linked = new ApplicationUser { Id = Guid.NewGuid(), UserName = "d@example.test", Email = "d@example.test", DriverId = driver.Id };
        Assert.True(await rules.CanSignInAsync(linked));

        driver.IsActive = false;
        await db.SaveChangesAsync();
        Assert.False(await rules.CanSignInAsync(linked));

        Assert.False(await rules.CanSignInAsync(new ApplicationUser { IsActive = false }));
        Assert.True(await rules.CanSignInAsync(new ApplicationUser()));
    }

    [Fact]
    public async Task CanSignIn_RejectsDriverRoleAccount_WithoutDriverId()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        await rules.EnsureRolesAsync();
        var user = await CreateUser(scope, "unlinked.driver@example.test");
        Assert.True((await rules.SetSingleRoleAsync(user, AppRole.Driver)).Succeeded);

        Assert.False(await rules.CanSignInAsync(user));
    }

    [Fact]
    public async Task CanSignIn_DriverRoleAccount_RequiresExistingActiveDriver()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await rules.EnsureRolesAsync();

        var activeDriver = SeedDriver(db, active: true);
        var inactiveDriver = SeedDriver(db, active: false);

        var activeDriverUser = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "active.driver@example.test",
            Email = "active.driver@example.test",
            DriverId = activeDriver.Id
        };
        Assert.True((await users.CreateAsync(activeDriverUser, AuthTestHost.StrongPassword)).Succeeded);
        Assert.True((await rules.SetSingleRoleAsync(activeDriverUser, AppRole.Driver)).Succeeded);

        var inactiveDriverUser = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "inactive.driver@example.test",
            Email = "inactive.driver@example.test",
            DriverId = inactiveDriver.Id
        };
        Assert.True((await users.CreateAsync(inactiveDriverUser, AuthTestHost.StrongPassword)).Succeeded);
        Assert.True((await rules.SetSingleRoleAsync(inactiveDriverUser, AppRole.Driver)).Succeeded);

        var missingDriverUser = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "missing.driver@example.test",
            Email = "missing.driver@example.test",
            DriverId = Guid.NewGuid()
        };
        Assert.True((await users.CreateAsync(missingDriverUser, AuthTestHost.StrongPassword)).Succeeded);
        Assert.True((await rules.SetSingleRoleAsync(missingDriverUser, AppRole.Driver)).Succeeded);

        Assert.True(await rules.CanSignInAsync(activeDriverUser));
        Assert.False(await rules.CanSignInAsync(inactiveDriverUser));
        Assert.False(await rules.CanSignInAsync(missingDriverUser));
    }

    [Fact]
    public async Task CanSignIn_PreservesAdministratorAndOperationsStaffBehavior()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        await rules.EnsureRolesAsync();

        var admin = await CreateUser(scope, "admin@example.test", active: true);
        Assert.True((await rules.SetSingleRoleAsync(admin, AppRole.Administrator)).Succeeded);

        var staff = await CreateUser(scope, "staff@example.test", active: true);
        staff.OperationsDesignation = OperationsDesignation.Supervisor;
        Assert.True((await rules.SetSingleRoleAsync(staff, AppRole.OperationsStaff)).Succeeded);

        var inactiveStaff = await CreateUser(scope, "inactive.staff@example.test", active: false);
        Assert.True((await rules.SetSingleRoleAsync(inactiveStaff, AppRole.OperationsStaff)).Succeeded);

        Assert.True(await rules.CanSignInAsync(admin));
        Assert.True(await rules.CanSignInAsync(staff));
        Assert.False(await rules.CanSignInAsync(inactiveStaff));
    }

    [Fact]
    public async Task UpdateEmail_UpdatesEmailAndUserNameTogether_AndRotatesSecurityStamp()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

        var user = await CreateUser(scope, "old.email@example.test");
        user.EmailConfirmed = true;
        await db.SaveChangesAsync();
        var originalStamp = user.SecurityStamp;

        var result = await rules.UpdateEmailAsync(user, "  new.o'brien+tag@example.test  ");

        Assert.True(result.Succeeded, string.Join(";", result.Errors.Select(e => e.Description)));
        Assert.Equal("new.o'brien+tag@example.test", user.Email);
        Assert.Equal("new.o'brien+tag@example.test", user.UserName);
        Assert.Equal("NEW.O'BRIEN+TAG@EXAMPLE.TEST", user.NormalizedEmail);
        Assert.Equal("NEW.O'BRIEN+TAG@EXAMPLE.TEST", user.NormalizedUserName);
        Assert.False(user.EmailConfirmed);
        Assert.NotEqual(originalStamp, user.SecurityStamp);
    }

    [Fact]
    public async Task UpdateEmail_SupportsConfirmedEmailChangeFlow()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();

        var user = await CreateUser(scope, "before@example.test");
        var result = await rules.UpdateEmailAsync(user, "confirmed@example.test", emailConfirmed: true);

        Assert.True(result.Succeeded);
        Assert.Equal("confirmed@example.test", user.Email);
        Assert.Equal("confirmed@example.test", user.UserName);
        Assert.True(user.EmailConfirmed);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData("not-an-email")]
    [InlineData("@example.test")]
    [InlineData("user@")]
    public async Task UpdateEmail_RejectsInvalidOrEmptyEmail_WithoutMutatingUser(string badEmail)
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();

        var user = await CreateUser(scope, "keep@example.test");
        var originalStamp = user.SecurityStamp;

        var result = await rules.UpdateEmailAsync(user, badEmail);

        Assert.False(result.Succeeded);
        Assert.Equal("keep@example.test", user.Email);
        Assert.Equal("keep@example.test", user.UserName);
        Assert.Equal("KEEP@EXAMPLE.TEST", user.NormalizedEmail);
        Assert.Equal("KEEP@EXAMPLE.TEST", user.NormalizedUserName);
        Assert.Equal(originalStamp, user.SecurityStamp);
    }

    [Fact]
    public async Task UpdateEmail_RejectsDuplicateEmail_WithoutMutatingUser()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();

        await CreateUser(scope, "taken@example.test");
        var user = await CreateUser(scope, "original@example.test");
        var originalStamp = user.SecurityStamp;

        var result = await rules.UpdateEmailAsync(user, "TAKEN@example.test");

        Assert.False(result.Succeeded);
        Assert.Equal("original@example.test", user.Email);
        Assert.Equal("original@example.test", user.UserName);
        Assert.Equal(originalStamp, user.SecurityStamp);
    }

    [Fact]
    public async Task UpdateEmail_IsNoOp_WhenEmailAndConfirmationAreUnchanged()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();

        var user = await CreateUser(scope, "same@example.test");
        var originalStamp = user.SecurityStamp;

        var result = await rules.UpdateEmailAsync(user, "same@example.test");

        Assert.True(result.Succeeded);
        Assert.Equal(originalStamp, user.SecurityStamp);
    }
}

public class RoleCreationTests
{
    private sealed class RacingRules : LoginAccountRules
    {
        private readonly Func<string, Task<IdentityResult>> _create;
        public RacingRules(CubeTwinDbContext db, UserManager<ApplicationUser> u, RoleManager<ApplicationRole> r,
            Func<string, Task<IdentityResult>> create) : base(db, u, r) => _create = create;
        protected override Task<IdentityResult> CreateRoleAsync(string name) => _create(name);
    }

    private static DbUpdateException UniqueViolation() =>
        new("race", new PostgresException("duplicate key", "ERROR", "ERROR", "23505"));

    [Fact]
    public async Task UniqueViolation_IsAnError_WhenTheRoleStillDoesNotExist()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        var rules = new RacingRules(db, users, roles, _ => throw UniqueViolation());

        await Assert.ThrowsAsync<InvalidOperationException>(() => rules.EnsureRolesAsync());
    }

    [Fact]
    public async Task UniqueViolation_IsTolerated_OnlyIfRoleAppearsAfterTheFailedInsert()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        var rules = new RacingRules(db, users, roles, async name =>
        {
            // The competing process commits the role just before our insert fails.
            db.Roles.Add(new ApplicationRole(name) { NormalizedName = name.ToUpperInvariant() });
            await db.SaveChangesAsync();
            throw UniqueViolation();
        });

        await rules.EnsureRolesAsync();

        Assert.Equal(3, await db.Roles.CountAsync());
    }

    [Fact]
    public async Task UnrelatedDatabaseExceptions_AreNotSwallowed()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        var other = new RacingRules(db, users, roles, _ =>
            throw new DbUpdateException("other", new PostgresException("fk", "ERROR", "ERROR", "23503")));
        await Assert.ThrowsAsync<DbUpdateException>(() => other.EnsureRolesAsync());

        var generic = new RacingRules(db, users, roles, _ => throw new TimeoutException());
        await Assert.ThrowsAsync<TimeoutException>(() => generic.EnsureRolesAsync());
    }

    [Fact]
    public async Task EnsureRoles_IsIdempotent()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        await rules.EnsureRolesAsync();
        await rules.EnsureRolesAsync();
        Assert.Equal(3, await db.Roles.CountAsync());
    }

    [Fact]
    public void IsUniqueViolation_RecognisesOnlySqlState23505()
    {
        Assert.True(LoginAccountRules.IsUniqueViolation(UniqueViolation()));
        Assert.False(LoginAccountRules.IsUniqueViolation(
            new DbUpdateException("x", new PostgresException("fk", "ERROR", "ERROR", "23503"))));
        Assert.False(LoginAccountRules.IsUniqueViolation(new DbUpdateException("x")));
    }
}

public class ModelConstraintDefinitionTests
{
    [Fact]
    public void Model_DeclaresTheExpectedConstraintsAndIndexes()
    {
        using var sp = AuthTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

        var users = db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model.FindEntityType(typeof(ApplicationUser))!;
        var checks = users.GetCheckConstraints().Select(c => c.Name).ToHashSet();
        Assert.Contains("CK_users_Driver_Or_Designation", checks);
        Assert.Contains("CK_users_OperationsDesignation_Valid", checks);
        Assert.Contains("CK_users_Email_Is_UserName", checks);

        foreach (var name in new[] { "Email", "NormalizedEmail", "UserName", "NormalizedUserName" })
            Assert.False(users.FindProperty(name)!.IsNullable);

        var userRoles = db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model.FindEntityType(typeof(IdentityUserRole<Guid>))!;
        Assert.Contains(userRoles.GetIndexes(), i =>
            i.IsUnique && i.Properties.Count == 1 && i.Properties[0].Name == "UserId");
        Assert.Contains(users.GetIndexes(), i =>
            i.IsUnique && i.Properties.Count == 1 && i.Properties[0].Name == "DriverId");
    }
}

/// <summary>
/// Real PostgreSQL verification of the schema. Runs only when CUBETWIN_TEST_POSTGRES is set to the
/// connection string of a SEPARATE, disposable database (never Supabase / production). The test
/// applies all migrations to that database and creates and deletes rows in it.
/// </summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public const string EnvVar = "CUBETWIN_TEST_POSTGRES";

    public PostgresFactAttribute()
    {
        var cs = Environment.GetEnvironmentVariable(EnvVar);
        if (string.IsNullOrWhiteSpace(cs))
            Skip = $"Set {EnvVar} to a disposable PostgreSQL database connection string to run.";
        else if (cs.Contains("supabase", StringComparison.OrdinalIgnoreCase))
            Skip = $"{EnvVar} must not point at Supabase.";
    }
}

[CollectionDefinition("PostgresAuth", DisableParallelization = true)]
public sealed class PostgresAuthCollectionDefinition { }

[Collection("PostgresAuth")]
public class PostgresAuthSchemaTests
{
    private const string PreviousMigrationId = "20261206165515_AddDriverRegistryAndAssignments";

    private static string ConnectionString =>
        Environment.GetEnvironmentVariable(PostgresFactAttribute.EnvVar)!;

    private static ServiceProvider BuildPostgresServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<CubeTwinDbContext>(o => o.UseNpgsql(ConnectionString));
        services
            .AddIdentityCore<ApplicationUser>(IdentitySecuritySettings.Apply)
            .AddRoles<ApplicationRole>()
            .AddUserValidator<EmailAsUserNameValidator>()
            .AddEntityFrameworkStores<CubeTwinDbContext>();
        services.AddScoped<LoginAccountRules>();
        services.AddScoped<AdminBootstrapper>();
        return services.BuildServiceProvider();
    }

    private static async Task EnsureMigratedAsync(IServiceProvider sp)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        await db.Database.MigrateAsync();
    }

    private static async Task ClearAuthTablesAsync(IServiceProvider sp)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        await db.Database.ExecuteSqlRawAsync(
            "DELETE FROM user_roles; DELETE FROM user_claims; DELETE FROM user_logins; DELETE FROM user_tokens; DELETE FROM role_claims; DELETE FROM users; DELETE FROM roles;");
    }

    private static ApplicationUser NewUser(string email) => new()
    {
        Id = Guid.NewGuid(),
        UserName = email,
        Email = email,
        NormalizedUserName = email.ToUpperInvariant(),
        NormalizedEmail = email.ToUpperInvariant()
    };

    private static PostgresException AssertPostgresError(Exception ex, string expectedSqlState)
    {
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (current is PostgresException pg)
            {
                Assert.Equal(expectedSqlState, pg.SqlState);
                return pg;
            }
        }
        throw new Xunit.Sdk.XunitException($"Expected PostgresException with SqlState {expectedSqlState}, but got {ex.GetType().Name}: {ex.Message}");
    }

    private sealed class FailingRoleAssignmentRules : LoginAccountRules
    {
        public FailingRoleAssignmentRules(
            CubeTwinDbContext db,
            UserManager<ApplicationUser> users,
            RoleManager<ApplicationRole> roles) : base(db, users, roles) { }

        public override Task<IdentityResult> SetSingleRoleAsync(ApplicationUser user, AppRole role) =>
            Task.FromResult(IdentityResult.Failed(new IdentityError
            {
                Code = "SimulatedFailure",
                Description = "Simulated role assignment failure for rollback test."
            }));
    }

    [PostgresFact]
    public async Task ExplicitFalse_IsPersistedByPostgres_AndDefaultsAreTrue()
    {
        using var sp = BuildPostgresServices();
        await EnsureMigratedAsync(sp);
        await ClearAuthTablesAsync(sp);

        try
        {
            using var scope = sp.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

            var falseEmail = $"pg-false-{Guid.NewGuid():N}@example.test";
            var falseUser = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = falseEmail,
                Email = falseEmail,
                IsActive = false,
                MustSetPassword = false
            };
            Assert.True((await users.CreateAsync(falseUser, AuthTestHost.StrongPassword)).Succeeded);

            var defaultEmail = $"pg-default-{Guid.NewGuid():N}@example.test";
            var defaultUser = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = defaultEmail,
                Email = defaultEmail
            };
            Assert.True((await users.CreateAsync(defaultUser, AuthTestHost.StrongPassword)).Succeeded);

            db.ChangeTracker.Clear();

            var loadedFalse = await db.Users.SingleAsync(x => x.Id == falseUser.Id);
            Assert.False(loadedFalse.IsActive);
            Assert.False(loadedFalse.MustSetPassword);

            var loadedDefault = await db.Users.SingleAsync(x => x.Id == defaultUser.Id);
            Assert.True(loadedDefault.IsActive);
            Assert.True(loadedDefault.MustSetPassword);
        }
        finally
        {
            await ClearAuthTablesAsync(sp);
        }
    }

    [PostgresFact]
    public async Task AdminBootstrapper_SingleExecution_CreatesAdmin_AndRefusesSecondRun()
    {
        using var sp = BuildPostgresServices();
        await EnsureMigratedAsync(sp);
        await ClearAuthTablesAsync(sp);

        try
        {
            using var scope = sp.CreateScope();
            var bootstrapper = scope.ServiceProvider.GetRequiredService<AdminBootstrapper>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

            var email = $"pg-admin-{Guid.NewGuid():N}@example.test";
            var first = await bootstrapper.CreateFirstAdministratorAsync(email, AuthTestHost.StrongPassword);
            Assert.True(first.Succeeded, first.Message);

            db.ChangeTracker.Clear();
            var admin = await users.FindByEmailAsync(email);
            Assert.NotNull(admin);
            Assert.True(admin!.IsActive);
            Assert.False(admin.MustSetPassword);
            Assert.Equal(new[] { "Administrator" }, (await users.GetRolesAsync(admin)).ToArray());

            var second = await bootstrapper.CreateFirstAdministratorAsync($"pg-admin2-{Guid.NewGuid():N}@example.test", AuthTestHost.StrongPassword);
            Assert.False(second.Succeeded);
            Assert.Single(await users.GetUsersInRoleAsync("Administrator"));
        }
        finally
        {
            await ClearAuthTablesAsync(sp);
        }
    }

    [PostgresFact]
    public async Task AdminBootstrapper_ConcurrentExecutions_CreateOnlyOneActiveAdministrator()
    {
        using var sp = BuildPostgresServices();
        await EnsureMigratedAsync(sp);
        await ClearAuthTablesAsync(sp);

        try
        {
            async Task<BootstrapResult> RunInFreshScopeAsync(string email)
            {
                using var scope = sp.CreateScope();
                var bootstrapper = scope.ServiceProvider.GetRequiredService<AdminBootstrapper>();
                return await bootstrapper.CreateFirstAdministratorAsync(email, AuthTestHost.StrongPassword);
            }

            var results = await Task.WhenAll(
                RunInFreshScopeAsync($"pg-race-a-{Guid.NewGuid():N}@example.test"),
                RunInFreshScopeAsync($"pg-race-b-{Guid.NewGuid():N}@example.test"),
                RunInFreshScopeAsync($"pg-race-c-{Guid.NewGuid():N}@example.test"));

            Assert.Equal(1, results.Count(r => r.Succeeded));
            Assert.Equal(2, results.Count(r => !r.Succeeded));

            using var verifyScope = sp.CreateScope();
            var users = verifyScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var admins = await users.GetUsersInRoleAsync("Administrator");
            Assert.Single(admins, a => a.IsActive);
        }
        finally
        {
            await ClearAuthTablesAsync(sp);
        }
    }

    [PostgresFact]
    public async Task AdminBootstrapper_RollsBackUserCreation_WhenRoleAssignmentFails()
    {
        using var sp = BuildPostgresServices();
        await EnsureMigratedAsync(sp);
        await ClearAuthTablesAsync(sp);

        try
        {
            var email = $"pg-rollback-{Guid.NewGuid():N}@example.test";
            using (var scope = sp.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
                var failingRules = new FailingRoleAssignmentRules(db, users, roles);
                var bootstrapper = new AdminBootstrapper(db, users, failingRules);

                var result = await bootstrapper.CreateFirstAdministratorAsync(email, AuthTestHost.StrongPassword);
                Assert.False(result.Succeeded);
            }

            using var verifyScope = sp.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
            Assert.False(await verifyDb.Users.AnyAsync(u => u.Email == email));
        }
        finally
        {
            await ClearAuthTablesAsync(sp);
        }
    }

    [PostgresFact]
    public async Task SetSingleRole_ReplacesRoleAtomically_WithUniqueUserRoleIndex()
    {
        using var sp = BuildPostgresServices();
        await EnsureMigratedAsync(sp);
        await ClearAuthTablesAsync(sp);

        try
        {
            using var scope = sp.CreateScope();
            var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

            await rules.EnsureRolesAsync();

            var email = $"pg-role-swap-{Guid.NewGuid():N}@example.test";
            var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email };
            Assert.True((await users.CreateAsync(user, AuthTestHost.StrongPassword)).Succeeded);

            Assert.True((await rules.SetSingleRoleAsync(user, AppRole.OperationsStaff)).Succeeded);
            var stampBefore = user.SecurityStamp;

            // Replacing OperationsStaff -> Driver must succeed under UX_user_roles_UserId.
            Assert.True((await rules.SetSingleRoleAsync(user, AppRole.Driver)).Succeeded);
            Assert.NotEqual(stampBefore, user.SecurityStamp);

            db.ChangeTracker.Clear();
            var reloaded = (await users.FindByIdAsync(user.Id.ToString()))!;
            Assert.Equal(new[] { "Driver" }, (await users.GetRolesAsync(reloaded)).ToArray());

            // Verify rollback if AddToRoleAsync fails after RemoveFromRolesAsync (missing target role).
            await db.Database.ExecuteSqlRawAsync("DELETE FROM roles WHERE \"NormalizedName\" = 'ADMINISTRATOR'");
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                rules.SetSingleRoleAsync(reloaded, AppRole.Administrator));

            db.ChangeTracker.Clear();
            var afterFailedSwap = (await users.FindByIdAsync(user.Id.ToString()))!;
            Assert.Equal(new[] { "Driver" }, (await users.GetRolesAsync(afterFailedSwap)).ToArray());
        }
        finally
        {
            await ClearAuthTablesAsync(sp);
        }
    }

    [PostgresFact]
    public async Task EnsureRoles_ConcurrentExecutions_HandleDuplicateRaceSafely()
    {
        using var sp = BuildPostgresServices();
        await EnsureMigratedAsync(sp);
        await ClearAuthTablesAsync(sp);

        try
        {
            async Task EnsureInFreshScopeAsync()
            {
                using var scope = sp.CreateScope();
                var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
                await rules.EnsureRolesAsync();
            }

            await Task.WhenAll(
                EnsureInFreshScopeAsync(),
                EnsureInFreshScopeAsync(),
                EnsureInFreshScopeAsync(),
                EnsureInFreshScopeAsync());

            using var verifyScope = sp.CreateScope();
            var db = verifyScope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
            var names = await db.Roles.Select(r => r.Name!).OrderBy(n => n).ToListAsync();
            Assert.Equal(new[] { "Administrator", "Driver", "OperationsStaff" }, names);
        }
        finally
        {
            await ClearAuthTablesAsync(sp);
        }
    }

    [PostgresFact]
    public async Task DriverId_UniqueIndex_AllowsMultipleNulls_AndRejectsDuplicateLink()
    {
        using var sp = BuildPostgresServices();
        await EnsureMigratedAsync(sp);
        await ClearAuthTablesAsync(sp);

        var driverId = Guid.NewGuid();
        try
        {
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

            var driver = new Driver
            {
                Id = driverId,
                DriverCode = "DRV-PG" + Guid.NewGuid().ToString("N")[..4],
                FullName = "Postgres Test Driver",
                IsActive = true
            };
            db.Drivers.Add(driver);
            db.Users.Add(NewUser($"pg-null-1-{Guid.NewGuid():N}@example.test"));
            db.Users.Add(NewUser($"pg-null-2-{Guid.NewGuid():N}@example.test"));
            await db.SaveChangesAsync();

            var linked1 = NewUser($"pg-drv-1-{Guid.NewGuid():N}@example.test");
            linked1.DriverId = driverId;
            db.Users.Add(linked1);
            await db.SaveChangesAsync();

            var linked2 = NewUser($"pg-drv-2-{Guid.NewGuid():N}@example.test");
            linked2.DriverId = driverId;
            db.Users.Add(linked2);
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            AssertPostgresError(ex, "23505");
        }
        finally
        {
            await ClearAuthTablesAsync(sp);
            using var cleanupScope = sp.CreateScope();
            var cleanupDb = cleanupScope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM drivers WHERE ""Id"" = {driverId}");
        }
    }

    [PostgresFact]
    public async Task DriverForeignKey_RejectsUnknownDriver_AndRestrictsDriverDeletion()
    {
        using var sp = BuildPostgresServices();
        await EnsureMigratedAsync(sp);
        await ClearAuthTablesAsync(sp);

        var driverId = Guid.NewGuid();
        try
        {
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

            // Unknown DriverId -> FK violation (23503).
            var orphan = NewUser($"pg-fk-missing-{Guid.NewGuid():N}@example.test");
            orphan.DriverId = Guid.NewGuid();
            db.Users.Add(orphan);
            var missingEx = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            AssertPostgresError(missingEx, "23503");
            db.ChangeTracker.Clear();

            // Linked Driver cannot be deleted (ON DELETE RESTRICT -> 23503).
            var driver = new Driver
            {
                Id = driverId,
                DriverCode = "DRV-FK" + Guid.NewGuid().ToString("N")[..4],
                FullName = "FK Restrict Driver",
                IsActive = true
            };
            var linkedUser = NewUser($"pg-fk-linked-{Guid.NewGuid():N}@example.test");
            linkedUser.DriverId = driverId;
            db.Drivers.Add(driver);
            db.Users.Add(linkedUser);
            await db.SaveChangesAsync();

            db.Drivers.Remove(driver);
            var deleteEx = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            AssertPostgresError(deleteEx, "23503");
        }
        finally
        {
            await ClearAuthTablesAsync(sp);
            using var cleanupScope = sp.CreateScope();
            var cleanupDb = cleanupScope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM drivers WHERE ""Id"" = {driverId}");
        }
    }

    [PostgresFact]
    public async Task NormalizedEmail_UniqueIndex_AndNotNullConstraints_AreEnforcedByPostgres()
    {
        using var sp = BuildPostgresServices();
        await EnsureMigratedAsync(sp);
        await ClearAuthTablesAsync(sp);

        try
        {
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

            var email = $"pg-uniq-{Guid.NewGuid():N}@example.test";
            db.Users.Add(NewUser(email));
            await db.SaveChangesAsync();

            var duplicate = NewUser(email.ToUpperInvariant());
            db.Users.Add(duplicate);
            var dupEx = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            AssertPostgresError(dupEx, "23505");
            db.ChangeTracker.Clear();

            // NOT NULL checks on Email, NormalizedEmail, UserName, NormalizedUserName (23502).
            var id1 = Guid.NewGuid();
            var nullEmailEx = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO users (""Id"",""UserName"",""NormalizedUserName"",""Email"",""NormalizedEmail"",""EmailConfirmed"",""PhoneNumberConfirmed"",""TwoFactorEnabled"",""LockoutEnabled"",""AccessFailedCount"",""IsActive"",""MustSetPassword"")
                   VALUES ({id1},'a@example.test','A@EXAMPLE.TEST',NULL,'A@EXAMPLE.TEST',false,false,false,false,0,true,true)"));
            Assert.Equal("23502", nullEmailEx.SqlState);

            var id2 = Guid.NewGuid();
            var nullNormEmailEx = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO users (""Id"",""UserName"",""NormalizedUserName"",""Email"",""NormalizedEmail"",""EmailConfirmed"",""PhoneNumberConfirmed"",""TwoFactorEnabled"",""LockoutEnabled"",""AccessFailedCount"",""IsActive"",""MustSetPassword"")
                   VALUES ({id2},'a@example.test','A@EXAMPLE.TEST','a@example.test',NULL,false,false,false,false,0,true,true)"));
            Assert.Equal("23502", nullNormEmailEx.SqlState);

            var id3 = Guid.NewGuid();
            var nullUserNameEx = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO users (""Id"",""UserName"",""NormalizedUserName"",""Email"",""NormalizedEmail"",""EmailConfirmed"",""PhoneNumberConfirmed"",""TwoFactorEnabled"",""LockoutEnabled"",""AccessFailedCount"",""IsActive"",""MustSetPassword"")
                   VALUES ({id3},NULL,'A@EXAMPLE.TEST','a@example.test','A@EXAMPLE.TEST',false,false,false,false,0,true,true)"));
            Assert.Equal("23502", nullUserNameEx.SqlState);

            var id4 = Guid.NewGuid();
            var nullNormUserNameEx = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO users (""Id"",""UserName"",""NormalizedUserName"",""Email"",""NormalizedEmail"",""EmailConfirmed"",""PhoneNumberConfirmed"",""TwoFactorEnabled"",""LockoutEnabled"",""AccessFailedCount"",""IsActive"",""MustSetPassword"")
                   VALUES ({id4},'a@example.test',NULL,'a@example.test','A@EXAMPLE.TEST',false,false,false,false,0,true,true)"));
            Assert.Equal("23502", nullNormUserNameEx.SqlState);
        }
        finally
        {
            await ClearAuthTablesAsync(sp);
        }
    }

    [PostgresFact]
    public async Task CheckConstraints_UniqueUserRole_AndCentralizedEmailUpdate_WorkOnPostgres()
    {
        using var sp = BuildPostgresServices();
        await EnsureMigratedAsync(sp);
        await ClearAuthTablesAsync(sp);

        var driverId = Guid.NewGuid();
        try
        {
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();

            // CK_users_OperationsDesignation_Valid (23514).
            var bad = NewUser($"pg-desig-{Guid.NewGuid():N}@example.test");
            var desigEx = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO users (""Id"",""UserName"",""NormalizedUserName"",""Email"",""NormalizedEmail"",""EmailConfirmed"",""PhoneNumberConfirmed"",""TwoFactorEnabled"",""LockoutEnabled"",""AccessFailedCount"",""IsActive"",""MustSetPassword"",""OperationsDesignation"")
                   VALUES ({bad.Id},{bad.UserName},{bad.NormalizedUserName},{bad.Email},{bad.NormalizedEmail},false,false,false,false,0,true,true,'Boss')"));
            Assert.Equal("23514", desigEx.SqlState);

            // CK_users_Driver_Or_Designation (23514).
            db.Drivers.Add(new Driver
            {
                Id = driverId,
                DriverCode = "DRV-CK" + Guid.NewGuid().ToString("N")[..4],
                FullName = "Constraint Driver",
                IsActive = true
            });
            await db.SaveChangesAsync();

            var both = NewUser($"pg-both-{Guid.NewGuid():N}@example.test");
            both.DriverId = driverId;
            both.OperationsDesignation = OperationsDesignation.Operator;
            db.Users.Add(both);
            var bothEx = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            AssertPostgresError(bothEx, "23514");
            db.ChangeTracker.Clear();

            // CK_users_Email_Is_UserName (23514).
            var mismatch = NewUser($"pg-mismatch-{Guid.NewGuid():N}@example.test");
            mismatch.UserName = "other@example.test";
            db.Users.Add(mismatch);
            var mismatchEx = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            AssertPostgresError(mismatchEx, "23514");
            db.ChangeTracker.Clear();

            // Centralized UpdateEmailAsync succeeds under CK_users_Email_Is_UserName.
            var initialEmail = $"pg-update-1-{Guid.NewGuid():N}@example.test";
            var managed = new ApplicationUser { Id = Guid.NewGuid(), UserName = initialEmail, Email = initialEmail };
            Assert.True((await users.CreateAsync(managed, AuthTestHost.StrongPassword)).Succeeded);

            var updatedEmail = $"pg-update-2-{Guid.NewGuid():N}@example.test";
            Assert.True((await rules.UpdateEmailAsync(managed, updatedEmail)).Succeeded);
            db.ChangeTracker.Clear();
            var reloaded = (await users.FindByIdAsync(managed.Id.ToString()))!;
            Assert.Equal(updatedEmail, reloaded.Email);
            Assert.Equal(updatedEmail, reloaded.UserName);

            // UX_user_roles_UserId (23505).
            var roleA = new ApplicationRole("PgTestRoleA") { NormalizedName = "PGTESTROLEA" };
            var roleB = new ApplicationRole("PgTestRoleB") { NormalizedName = "PGTESTROLEB" };
            db.AddRange(roleA, roleB);
            await db.SaveChangesAsync();

            db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = reloaded.Id, RoleId = roleA.Id });
            await db.SaveChangesAsync();
            db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = reloaded.Id, RoleId = roleB.Id });
            var roleEx = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            AssertPostgresError(roleEx, "23505");
        }
        finally
        {
            await ClearAuthTablesAsync(sp);
            using var cleanupScope = sp.CreateScope();
            var cleanupDb = cleanupScope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM drivers WHERE ""Id"" = {driverId}");
        }
    }

    [PostgresFact]
    public async Task MigrationDown_DropsOnlyIdentityTables_AndPreservesOperationalTables()
    {
        using var sp = BuildPostgresServices();
        await EnsureMigratedAsync(sp);
        await ClearAuthTablesAsync(sp);

        var driverId = Guid.NewGuid();
        try
        {
            using (var scope = sp.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
                db.Drivers.Add(new Driver
                {
                    Id = driverId,
                    DriverCode = "DRV-DN" + Guid.NewGuid().ToString("N")[..4],
                    FullName = "Rollback Preservation Driver",
                    IsActive = true
                });
                await db.SaveChangesAsync();

                var migrator = db.GetService<IMigrator>();
                await migrator.MigrateAsync(PreviousMigrationId);

                var tables = await db.Database
                    .SqlQueryRaw<string>(
                        "SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public'")
                    .ToListAsync();

                foreach (var identityTable in new[]
                    { "users", "roles", "user_roles", "user_claims", "user_logins", "user_tokens", "role_claims" })
                {
                    Assert.DoesNotContain(identityTable, tables);
                }

                Assert.Contains("drivers", tables);
                Assert.Contains("trucks", tables);
                Assert.Contains("parcels", tables);
                Assert.True(await db.Drivers.AsNoTracking().AnyAsync(d => d.Id == driverId));
            }
        }
        finally
        {
            using var restoreScope = sp.CreateScope();
            var restoreDb = restoreScope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
            await restoreDb.Database.MigrateAsync();
            await restoreDb.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM drivers WHERE ""Id"" = {driverId}");
        }
    }
}
