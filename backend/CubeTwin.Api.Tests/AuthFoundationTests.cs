using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CubeTwin.Api.Tests;

public class LoginRoleMapperTests
{
    [Theory]
    [InlineData(AppRole.Administrator, null, UserRole.SystemAdministrator)]
    [InlineData(AppRole.OperationsStaff, OperationsDesignation.Supervisor, UserRole.OperationsSupervisor)]
    [InlineData(AppRole.OperationsStaff, OperationsDesignation.Operator, UserRole.WarehouseOperator)]
    [InlineData(AppRole.Driver, null, UserRole.DeliveryDriver)]
    public void ToUserRole_MapsValidCombinations(AppRole role, OperationsDesignation? designation, UserRole expected)
    {
        Assert.Equal(expected, LoginRoleMapper.ToUserRole(role, designation));
    }

    [Fact]
    public void LegacyRoles_AreNotProducedByTheMapper()
    {
        var produced = new[]
        {
            LoginRoleMapper.ToUserRole(AppRole.Administrator, null),
            LoginRoleMapper.ToUserRole(AppRole.OperationsStaff, OperationsDesignation.Supervisor),
            LoginRoleMapper.ToUserRole(AppRole.OperationsStaff, OperationsDesignation.Operator),
            LoginRoleMapper.ToUserRole(AppRole.Driver, null)
        };
        Assert.DoesNotContain(UserRole.Dispatcher, produced);
        Assert.DoesNotContain(UserRole.ManagementViewer, produced);
    }

    [Fact]
    public void ExistingUserRole_ValuesAreUnchanged()
    {
        Assert.Equal(
            new[] { "SystemAdministrator", "OperationsSupervisor", "Dispatcher", "WarehouseOperator", "DeliveryDriver", "ManagementViewer" },
            Enum.GetNames<UserRole>());
    }

    [Fact]
    public void Validate_AcceptsValidCombinations()
    {
        var driverId = Guid.NewGuid();
        Assert.Null(LoginRoleMapper.Validate(AppRole.Administrator, null, null));
        Assert.Null(LoginRoleMapper.Validate(AppRole.OperationsStaff, OperationsDesignation.Operator, null));
        Assert.Null(LoginRoleMapper.Validate(AppRole.OperationsStaff, OperationsDesignation.Supervisor, null));
        Assert.Null(LoginRoleMapper.Validate(AppRole.Driver, null, driverId));
    }

    [Theory]
    [InlineData(AppRole.Administrator, OperationsDesignation.Supervisor, false)]
    [InlineData(AppRole.Administrator, null, true)]
    [InlineData(AppRole.OperationsStaff, null, false)]
    [InlineData(AppRole.OperationsStaff, OperationsDesignation.Supervisor, true)]
    [InlineData(AppRole.Driver, null, false)]
    [InlineData(AppRole.Driver, OperationsDesignation.Operator, true)]
    public void Validate_RejectsInvalidCombinations(AppRole role, OperationsDesignation? designation, bool withDriver)
    {
        Guid? driverId = withDriver ? Guid.NewGuid() : null;
        Assert.NotNull(LoginRoleMapper.Validate(role, designation, driverId));
        Assert.False(LoginRoleMapper.IsValid(role, designation, driverId));
    }

    [Fact]
    public void Validate_RejectsUndefinedValuesAndEmptyDriverId()
    {
        Assert.NotNull(LoginRoleMapper.Validate((AppRole)99, null, null));
        Assert.NotNull(LoginRoleMapper.Validate(AppRole.OperationsStaff, (OperationsDesignation)99, null));
        Assert.NotNull(LoginRoleMapper.Validate(AppRole.Driver, null, Guid.Empty));
    }

    [Theory]
    [InlineData(AppRole.Administrator, OperationsDesignation.Operator)]
    [InlineData(AppRole.OperationsStaff, null)]
    [InlineData(AppRole.Driver, OperationsDesignation.Supervisor)]
    public void ToUserRole_ThrowsForInvalidCombinations(AppRole role, OperationsDesignation? designation)
    {
        Assert.Throws<ArgumentException>(() => LoginRoleMapper.ToUserRole(role, designation));
    }

    [Fact]
    public void TryParseRoleName_OnlyAcceptsExactRoleNames()
    {
        Assert.True(LoginRoleMapper.TryParseRoleName("OperationsStaff", out var role));
        Assert.Equal(AppRole.OperationsStaff, role);
        Assert.False(LoginRoleMapper.TryParseRoleName("operationsstaff", out _));
        Assert.False(LoginRoleMapper.TryParseRoleName("Dispatcher", out _));
        Assert.False(LoginRoleMapper.TryParseRoleName(null, out _));
    }
}

public class AuthFoundationTests
{
    private const string StrongPassword = "Test-Only-Passw0rd-123!";

    private static ServiceProvider BuildServices()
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
        services.AddScoped<IDriverService, DriverService>();
        return services.BuildServiceProvider();
    }

    private static Driver SeedDriver(CubeTwinDbContext db, string code = "DRV-0001")
    {
        var driver = new Driver { Id = Guid.NewGuid(), DriverCode = code, FullName = "Test Driver" };
        db.Drivers.Add(driver);
        db.SaveChanges();
        return driver;
    }

    [Fact]
    public async Task Bootstrap_CreatesFirstAdministrator_WithSingleRoleAndNoLinks()
    {
        using var sp = BuildServices();
        using var scope = sp.CreateScope();
        var bootstrapper = scope.ServiceProvider.GetRequiredService<AdminBootstrapper>();

        var result = await bootstrapper.CreateFirstAdministratorAsync("first.admin@example.test", StrongPassword);

        Assert.True(result.Succeeded);
        Assert.DoesNotContain(StrongPassword, result.Message);

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await users.FindByEmailAsync("first.admin@example.test");
        Assert.NotNull(admin);
        Assert.True(admin!.IsActive);
        Assert.False(admin.MustSetPassword);
        Assert.Null(admin.DriverId);
        Assert.Null(admin.OperationsDesignation);
        Assert.NotEqual(StrongPassword, admin.PasswordHash); // stored hashed
        Assert.Equal(new[] { "Administrator" }, (await users.GetRolesAsync(admin)).ToArray());
    }

    [Fact]
    public async Task Bootstrap_RefusesWhenActiveAdministratorExists()
    {
        using var sp = BuildServices();
        using var scope = sp.CreateScope();
        var bootstrapper = scope.ServiceProvider.GetRequiredService<AdminBootstrapper>();

        Assert.True((await bootstrapper.CreateFirstAdministratorAsync("one@example.test", StrongPassword)).Succeeded);
        var second = await bootstrapper.CreateFirstAdministratorAsync("two@example.test", StrongPassword);

        Assert.False(second.Succeeded);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Single(await users.GetUsersInRoleAsync("Administrator"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", StrongPassword)]
    [InlineData("admin@example.test", " ")]
    public async Task Bootstrap_RefusesMissingCredentials(string? email, string? password)
    {
        using var sp = BuildServices();
        using var scope = sp.CreateScope();
        var bootstrapper = scope.ServiceProvider.GetRequiredService<AdminBootstrapper>();

        var result = await bootstrapper.CreateFirstAdministratorAsync(email, password);

        Assert.False(result.Succeeded);
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        Assert.Empty(db.Users);
    }

    [Fact]
    public async Task Bootstrap_RejectsWeakPassword_AndCreatesNothing()
    {
        using var sp = BuildServices();
        using var scope = sp.CreateScope();
        var bootstrapper = scope.ServiceProvider.GetRequiredService<AdminBootstrapper>();

        var result = await bootstrapper.CreateFirstAdministratorAsync("weak@example.test", "short");

        Assert.False(result.Succeeded);
        Assert.DoesNotContain("short", result.Message.Replace("too short", ""));
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        Assert.Empty(db.Users);
    }

    [Fact]
    public async Task Bootstrap_AllowsNewAdministratorOnlyWhenExistingOneIsInactive()
    {
        using var sp = BuildServices();
        using var scope = sp.CreateScope();
        var bootstrapper = scope.ServiceProvider.GetRequiredService<AdminBootstrapper>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        await bootstrapper.CreateFirstAdministratorAsync("old@example.test", StrongPassword);
        var old = (await users.FindByEmailAsync("old@example.test"))!;
        old.IsActive = false;
        await users.UpdateAsync(old);

        var result = await bootstrapper.CreateFirstAdministratorAsync("new@example.test", StrongPassword);
        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task EnsureRoles_CreatesExactlyTheThreeLoginRoles_AndIsIdempotent()
    {
        using var sp = BuildServices();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();

        await rules.EnsureRolesAsync();
        await rules.EnsureRolesAsync();

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var names = roles.Roles.Select(r => r.Name!).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { "Administrator", "Driver", "OperationsStaff" }, names);
    }

    [Fact]
    public async Task SetSingleRole_ReplacesExistingRole()
    {
        using var sp = BuildServices();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await rules.EnsureRolesAsync();

        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = "staff@example.test", Email = "staff@example.test" };
        Assert.True((await users.CreateAsync(user)).Succeeded);

        Assert.True((await rules.SetSingleRoleAsync(user, AppRole.OperationsStaff)).Succeeded);
        Assert.True((await rules.SetSingleRoleAsync(user, AppRole.Administrator)).Succeeded);

        Assert.Equal(new[] { "Administrator" }, (await users.GetRolesAsync(user)).ToArray());
    }

    [Fact]
    public async Task Validate_DriverAccount_RequiresExistingUnlinkedDriver()
    {
        using var sp = BuildServices();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var driver = SeedDriver(db);

        // Unknown driver.
        Assert.NotNull(await rules.ValidateAsync(AppRole.Driver, null, Guid.NewGuid()));
        // Existing driver, not yet linked.
        Assert.Null(await rules.ValidateAsync(AppRole.Driver, null, driver.Id));

        var account = new ApplicationUser
        {
            Id = Guid.NewGuid(), UserName = "driver1@example.test", Email = "driver1@example.test", DriverId = driver.Id
        };
        Assert.True((await users.CreateAsync(account)).Succeeded);

        // Already linked to another login.
        Assert.NotNull(await rules.ValidateAsync(AppRole.Driver, null, driver.Id));
        // The same account may be re-validated against its own driver.
        Assert.Null(await rules.ValidateAsync(AppRole.Driver, null, driver.Id, existingUserId: account.Id));
    }

    [Fact]
    public async Task Validate_RejectsInvalidRoleCombinationsBeforeTouchingTheDatabase()
    {
        using var sp = BuildServices();
        using var scope = sp.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();

        Assert.NotNull(await rules.ValidateAsync(AppRole.OperationsStaff, null, null));
        Assert.NotNull(await rules.ValidateAsync(AppRole.Administrator, null, Guid.NewGuid()));
        Assert.Null(await rules.ValidateAsync(AppRole.OperationsStaff, OperationsDesignation.Operator, null));
    }

    [Fact]
    public async Task RegisteringADriver_DoesNotCreateALoginAccount()
    {
        using var sp = BuildServices();
        using var scope = sp.CreateScope();
        var driverService = scope.ServiceProvider.GetRequiredService<IDriverService>();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

        var result = await driverService.CreateAsync(new CreateDriverRequest(
            FullName: "Test Driver",
            PhoneNumber: "+15550100001",
            DrivingLicenceNumber: "DL-998877",
            LicenceExpiryDate: DateOnly.FromDateTime(DateTime.UtcNow.AddYears(1)),
            IsActive: true));

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Value);
        Assert.Single(db.Drivers);
        Assert.Empty(db.Users);
    }
}
