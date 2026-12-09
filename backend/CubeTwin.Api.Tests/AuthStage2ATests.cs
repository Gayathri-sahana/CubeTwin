using System.Security.Claims;
using System.Text.Json;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace CubeTwin.Api.Tests;

// NOTE: These Stage 2A tests run against EF Core InMemory and in-process ASP.NET Core services.
// They verify Stage 2A application logic, cookie/CSRF/Data Protection configuration, claims,
// policies, SecurityStamp validation, login/logout/me, and invitation token flows.
// They do NOT prove PostgreSQL-specific constraints or advisory locks.

internal sealed class FakeHostEnvironment : IHostEnvironment
{
    public string EnvironmentName { get; set; } = Environments.Development;
    public string ApplicationName { get; set; } = "CubeTwin.Api";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}

internal static class Stage2ATestHost
{
    public const string StrongPassword = "Test-Only-Passw0rd-123!";

    public static ServiceProvider Build(
        string? environmentName = null,
        TimeSpan? tokenLifespan = null,
        TimeSpan? stampValidationInterval = null)
    {
        var dbName = Guid.NewGuid().ToString();
        var env = new FakeHostEnvironment { EnvironmentName = environmentName ?? Environments.Development };
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(env);
        services.AddHttpContextAccessor();

        // Ephemeral in-memory Data Protection for unit tests (never writes to repo or temp).
        services.AddDataProtection()
            .SetApplicationName(DataProtectionConfiguration.ApplicationName)
            .UseEphemeralDataProtectionProvider();

        services.AddDbContext<CubeTwinDbContext>(o => o.UseInMemoryDatabase(dbName));

        services
            .AddIdentityCore<ApplicationUser>(IdentitySecuritySettings.Apply)
            .AddRoles<ApplicationRole>()
            .AddUserValidator<EmailAsUserNameValidator>()
            .AddClaimsPrincipalFactory<CubeTwinClaimsPrincipalFactory>()
            .AddEntityFrameworkStores<CubeTwinDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        services.AddScoped<ISecurityStampValidator, CubeTwinSecurityStampValidator>();
        services.Configure<SecurityStampValidatorOptions>(o =>
        {
            o.ValidationInterval = stampValidationInterval ?? IdentityAuthConfiguration.SecurityStampValidationInterval;
        });
        services.Configure<DataProtectionTokenProviderOptions>(o =>
        {
            o.TokenLifespan = tokenLifespan ?? IdentityAuthConfiguration.InvitationTokenLifespan;
        });

        services
            .AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddIdentityCookies();

        services.ConfigureApplicationCookie(o =>
        {
            IdentityAuthConfiguration.ConfigureApplicationCookie(o, env);
        });

        services.AddAntiforgery(o =>
        {
            IdentityAuthConfiguration.ConfigureAntiforgery(o, env);
        });

        services.AddAuthorization(AuthPolicies.Configure);

        services.AddScoped<LoginAccountRules>();
        services.AddScoped<IAuthService, AuthService>();

        return services.BuildServiceProvider();
    }

    public static DefaultHttpContext AttachHttpContext(IServiceScope scope)
    {
        var httpContext = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider
        };
        httpContext.Response.Body = new MemoryStream();
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = httpContext;
        return httpContext;
    }

    public static async Task<ApplicationUser> SeedUserAsync(
        IServiceScope scope,
        string email,
        AppRole role,
        OperationsDesignation? designation = null,
        Guid? driverId = null,
        bool isActive = true,
        bool mustSetPassword = false,
        string? password = StrongPassword)
    {
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await rules.EnsureRolesAsync();

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = !mustSetPassword,
            IsActive = isActive,
            MustSetPassword = mustSetPassword,
            OperationsDesignation = designation,
            DriverId = driverId
        };

        var created = password is not null
            ? await users.CreateAsync(user, password)
            : await users.CreateAsync(user);
        Assert.True(created.Succeeded, string.Join(";", created.Errors.Select(e => e.Description)));

        var assigned = await rules.SetSingleRoleAsync(user, role);
        Assert.True(assigned.Succeeded, string.Join(";", assigned.Errors.Select(e => e.Description)));

        return user;
    }

    public static Driver SeedDriver(IServiceScope scope, bool active = true)
    {
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var driver = new Driver
        {
            Id = Guid.NewGuid(),
            DriverCode = "DRV-" + Guid.NewGuid().ToString("N")[..6],
            FullName = "Test Driver",
            IsActive = active
        };
        db.Drivers.Add(driver);
        db.SaveChanges();
        return driver;
    }
}

public class AuthStage2AConfigurationTests
{
    [Fact]
    public void ServiceRegistrations_ResolveExpectedStage2AImplementations()
    {
        using var sp = Stage2ATestHost.Build();
        using var scope = sp.CreateScope();

        var validator = scope.ServiceProvider.GetRequiredService<ISecurityStampValidator>();
        Assert.IsType<CubeTwinSecurityStampValidator>(validator);

        var claimsFactory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();
        Assert.IsType<CubeTwinClaimsPrincipalFactory>(claimsFactory);

        var authService = scope.ServiceProvider.GetRequiredService<IAuthService>();
        Assert.IsType<AuthService>(authService);

        var stampOptions = scope.ServiceProvider.GetRequiredService<IOptions<SecurityStampValidatorOptions>>().Value;
        Assert.Equal(TimeSpan.FromMinutes(1), stampOptions.ValidationInterval);

        var tokenOptions = scope.ServiceProvider.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>().Value;
        Assert.Equal(TimeSpan.FromHours(24), tokenOptions.TokenLifespan);

        var cookieOptions = scope.ServiceProvider
            .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);
        Assert.NotNull(cookieOptions.Events.OnValidatePrincipal);
    }

    [Fact]
    public void ApplicationCookieOptions_MatchDevelopmentAndProductionRequirements()
    {
        var devOptions = new CookieAuthenticationOptions();
        IdentityAuthConfiguration.ConfigureApplicationCookie(
            devOptions,
            new FakeHostEnvironment { EnvironmentName = Environments.Development });

        Assert.Equal("cubetwin.auth", devOptions.Cookie.Name);
        Assert.Equal("/", devOptions.Cookie.Path);
        Assert.Null(devOptions.Cookie.Domain);
        Assert.True(devOptions.Cookie.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, devOptions.Cookie.SameSite);
        Assert.Equal(CookieSecurePolicy.SameAsRequest, devOptions.Cookie.SecurePolicy);
        Assert.True(devOptions.SlidingExpiration);
        Assert.Equal(TimeSpan.FromHours(8), devOptions.ExpireTimeSpan);

        var prodOptions = new CookieAuthenticationOptions();
        IdentityAuthConfiguration.ConfigureApplicationCookie(
            prodOptions,
            new FakeHostEnvironment { EnvironmentName = Environments.Production });

        Assert.Equal("__Host-cubetwin.auth", prodOptions.Cookie.Name);
        Assert.Equal("/", prodOptions.Cookie.Path);
        Assert.Null(prodOptions.Cookie.Domain);
        Assert.True(prodOptions.Cookie.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, prodOptions.Cookie.SameSite);
        Assert.Equal(CookieSecurePolicy.Always, prodOptions.Cookie.SecurePolicy);
        Assert.True(prodOptions.SlidingExpiration);
        Assert.Equal(TimeSpan.FromHours(8), prodOptions.ExpireTimeSpan);
    }

    [Fact]
    public async Task CookieEvents_ReturnJsonProblemDetails401And403_WithoutRedirecting()
    {
        var options = new CookieAuthenticationOptions();
        IdentityAuthConfiguration.ConfigureApplicationCookie(
            options,
            new FakeHostEnvironment { EnvironmentName = Environments.Development });

        var scheme = new AuthenticationScheme(
            IdentityConstants.ApplicationScheme,
            IdentityConstants.ApplicationScheme,
            typeof(CookieAuthenticationHandler));

        var ctx401 = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        await options.Events.OnRedirectToLogin(
            new RedirectContext<CookieAuthenticationOptions>(ctx401, scheme, options, new AuthenticationProperties(), "/Account/Login"));
        Assert.Equal(StatusCodes.Status401Unauthorized, ctx401.Response.StatusCode);
        Assert.Null(ctx401.Response.Headers.Location.FirstOrDefault());
        ctx401.Response.Body.Position = 0;
        var problem401 = await JsonSerializer.DeserializeAsync<ProblemDetails>(ctx401.Response.Body);
        Assert.Equal(401, problem401?.Status);

        var ctx403 = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        await options.Events.OnRedirectToAccessDenied(
            new RedirectContext<CookieAuthenticationOptions>(ctx403, scheme, options, new AuthenticationProperties(), "/Account/AccessDenied"));
        Assert.Equal(StatusCodes.Status403Forbidden, ctx403.Response.StatusCode);
        Assert.Null(ctx403.Response.Headers.Location.FirstOrDefault());
        ctx403.Response.Body.Position = 0;
        var problem403 = await JsonSerializer.DeserializeAsync<ProblemDetails>(ctx403.Response.Body);
        Assert.Equal(403, problem403?.Status);
    }

    [Fact]
    public void DataProtection_ResolvesPersistentDevPath_AndFailsFastInProductionWhenUnconfigured()
    {
        var devEnv = new FakeHostEnvironment { EnvironmentName = Environments.Development };
        var emptyConfig = new ConfigurationBuilder().Build();

        var defaultDevDir = DataProtectionConfiguration.ResolveKeyDirectory(emptyConfig, devEnv);
        Assert.False(string.IsNullOrWhiteSpace(defaultDevDir));
        Assert.True(Path.IsPathRooted(defaultDevDir));
        Assert.EndsWith("DataProtectionKeys", defaultDevDir);

        var tempConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DataProtectionConfiguration.KeyDirectoryConfigKey] = Path.Combine(Path.GetTempPath(), "cubetwin-bad")
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() =>
            DataProtectionConfiguration.ResolveKeyDirectory(tempConfig, devEnv));

        // Path equal to ContentRootPath must be rejected.
        var equalContentRootConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DataProtectionConfiguration.KeyDirectoryConfigKey] = devEnv.ContentRootPath
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() =>
            DataProtectionConfiguration.ResolveKeyDirectory(equalContentRootConfig, devEnv));

        // Path nested inside ContentRootPath must be rejected.
        var nestedContentRootConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DataProtectionConfiguration.KeyDirectoryConfigKey] = Path.Combine(devEnv.ContentRootPath, "App_Data", "keys")
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() =>
            DataProtectionConfiguration.ResolveKeyDirectory(nestedContentRootConfig, devEnv));

        // Valid path outside ContentRootPath and outside temp is accepted.
        var validOutsidePath = DataProtectionConfiguration.GetDefaultLocalDevKeyDirectory();
        var validConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DataProtectionConfiguration.KeyDirectoryConfigKey] = validOutsidePath
            })
            .Build();
        Assert.Equal(
            Path.GetFullPath(validOutsidePath),
            DataProtectionConfiguration.ResolveKeyDirectory(validConfig, devEnv));

        var prodEnv = new FakeHostEnvironment { EnvironmentName = Environments.Production };
        Assert.Throws<InvalidOperationException>(() =>
            DataProtectionConfiguration.ResolveKeyDirectory(emptyConfig, prodEnv));
        Assert.Throws<InvalidOperationException>(() =>
            DataProtectionConfiguration.ResolveKeyDirectory(nestedContentRootConfig, prodEnv));

        var relativeProdConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DataProtectionConfiguration.KeyDirectoryConfigKey] = "relative/keys"
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() =>
            DataProtectionConfiguration.ResolveKeyDirectory(relativeProdConfig, prodEnv));

        // Production with KeyDirectory but missing CertificatePath must fail fast.
        var noCertProdConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DataProtectionConfiguration.KeyDirectoryConfigKey] = defaultDevDir
            })
            .Build();
        var services = new ServiceCollection();
        Assert.Throws<InvalidOperationException>(() =>
            services.AddCubeTwinDataProtection(noCertProdConfig, prodEnv));
    }

    [Fact]
    public void DataProtection_SetsApplicationNameToCubeTwin()
    {
        var services = new ServiceCollection();
        services.AddDataProtection()
            .SetApplicationName(DataProtectionConfiguration.ApplicationName)
            .UseEphemeralDataProtectionProvider();

        using var sp = services.BuildServiceProvider();
        var opts = sp.GetRequiredService<IOptions<DataProtectionOptions>>().Value;
        Assert.Equal("CubeTwin", opts.ApplicationDiscriminator);
    }
}

public class ClaimsAndPoliciesTests
{
    [Fact]
    public async Task ClaimsPrincipalFactory_EmitsExpectedClaimsForEachRole()
    {
        using var sp = Stage2ATestHost.Build();
        using var scope = sp.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var admin = await Stage2ATestHost.SeedUserAsync(scope, "admin@example.test", AppRole.Administrator);
        var adminPrincipal = await factory.CreateAsync(admin);
        Assert.Equal(admin.Id.ToString(), adminPrincipal.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Equal("admin@example.test", adminPrincipal.FindFirstValue(ClaimTypes.Email));
        Assert.True(adminPrincipal.IsInRole("Administrator"));
        Assert.Null(adminPrincipal.FindFirst(CubeTwinClaimTypes.Designation));
        Assert.Null(adminPrincipal.FindFirst(CubeTwinClaimTypes.DriverId));

        var supervisor = await Stage2ATestHost.SeedUserAsync(
            scope, "sup@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor);
        var supPrincipal = await factory.CreateAsync(supervisor);
        Assert.True(supPrincipal.IsInRole("OperationsStaff"));
        Assert.Equal("Supervisor", supPrincipal.FindFirstValue(CubeTwinClaimTypes.Designation));
        Assert.Null(supPrincipal.FindFirst(CubeTwinClaimTypes.DriverId));

        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverUser = await Stage2ATestHost.SeedUserAsync(
            scope, "drv@example.test", AppRole.Driver, driverId: driver.Id);
        var driverPrincipal = await factory.CreateAsync(driverUser);
        Assert.True(driverPrincipal.IsInRole("Driver"));
        Assert.Equal(driver.Id.ToString(), driverPrincipal.FindFirstValue(CubeTwinClaimTypes.DriverId));
        Assert.Null(driverPrincipal.FindFirst(CubeTwinClaimTypes.Designation));
    }

    [Fact]
    public async Task AuthorizationPolicies_EnforceRoleAndDesignationRules()
    {
        using var sp = Stage2ATestHost.Build();
        using var scope = sp.CreateScope();
        var authz = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var admin = await factory.CreateAsync(
            await Stage2ATestHost.SeedUserAsync(scope, "admin@example.test", AppRole.Administrator));
        var supervisor = await factory.CreateAsync(
            await Stage2ATestHost.SeedUserAsync(scope, "sup@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor));
        var op = await factory.CreateAsync(
            await Stage2ATestHost.SeedUserAsync(scope, "op@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator));
        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverUser = await factory.CreateAsync(
            await Stage2ATestHost.SeedUserAsync(scope, "drv@example.test", AppRole.Driver, driverId: driver.Id));
        var unlinkedDriver = await factory.CreateAsync(
            await Stage2ATestHost.SeedUserAsync(scope, "unlinked@example.test", AppRole.Driver));

        Assert.True((await authz.AuthorizeAsync(admin, AuthPolicies.AdminOnly)).Succeeded);
        Assert.False((await authz.AuthorizeAsync(supervisor, AuthPolicies.AdminOnly)).Succeeded);

        Assert.True((await authz.AuthorizeAsync(admin, AuthPolicies.SupervisorOrAdmin)).Succeeded);
        Assert.True((await authz.AuthorizeAsync(supervisor, AuthPolicies.SupervisorOrAdmin)).Succeeded);
        Assert.False((await authz.AuthorizeAsync(op, AuthPolicies.SupervisorOrAdmin)).Succeeded);

        Assert.True((await authz.AuthorizeAsync(op, AuthPolicies.OperationsStaffOrAdmin)).Succeeded);
        Assert.False((await authz.AuthorizeAsync(driverUser, AuthPolicies.OperationsStaffOrAdmin)).Succeeded);

        Assert.True((await authz.AuthorizeAsync(driverUser, AuthPolicies.DriverOnly)).Succeeded);
        Assert.False((await authz.AuthorizeAsync(unlinkedDriver, AuthPolicies.DriverOnly)).Succeeded);
        Assert.False((await authz.AuthorizeAsync(admin, AuthPolicies.DriverOnly)).Succeeded);

        Assert.True((await authz.AuthorizeAsync(op, AuthPolicies.ControlTowerAccess)).Succeeded);
        Assert.False((await authz.AuthorizeAsync(driverUser, AuthPolicies.ControlTowerAccess)).Succeeded);
    }
}

public class SecurityStampValidatorTests
{
    private static async Task<CookieValidatePrincipalContext> RunStampValidationAsync(
        IServiceScope scope,
        ClaimsPrincipal principal)
    {
        var httpContext = Stage2ATestHost.AttachHttpContext(scope);
        var options = scope.ServiceProvider
            .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);
        var scheme = new AuthenticationScheme(
            IdentityConstants.ApplicationScheme,
            IdentityConstants.ApplicationScheme,
            typeof(CookieAuthenticationHandler));
        var props = new AuthenticationProperties
        {
            IssuedUtc = DateTimeOffset.UtcNow.AddMinutes(-5)
        };
        var ticket = new AuthenticationTicket(principal, props, IdentityConstants.ApplicationScheme);
        var context = new CookieValidatePrincipalContext(httpContext, scheme, options, ticket);

        var validator = scope.ServiceProvider.GetRequiredService<ISecurityStampValidator>();
        await validator.ValidateAsync(context);
        return context;
    }

    [Fact]
    public async Task Validator_AcceptsValidActiveUser_AndRejectsInvalidStates()
    {
        using var sp = Stage2ATestHost.Build(stampValidationInterval: TimeSpan.Zero);
        using var scope = sp.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

        // 1. Valid active user -> accepted.
        var activeUser = await Stage2ATestHost.SeedUserAsync(scope, "ok@example.test", AppRole.Administrator);
        var activePrincipal = await factory.CreateAsync(activeUser);
        var okCtx = await RunStampValidationAsync(scope, activePrincipal);
        Assert.NotNull(okCtx.Principal);

        // 2. Rotated SecurityStamp -> rejected by base VerifySecurityStamp.
        await users.UpdateSecurityStampAsync(activeUser);
        var staleStampCtx = await RunStampValidationAsync(scope, activePrincipal);
        Assert.Null(staleStampCtx.Principal);

        // 3. Inactive user -> rejected.
        var freshPrincipal = await factory.CreateAsync(activeUser);
        activeUser.IsActive = false;
        await users.UpdateAsync(activeUser);
        var inactiveCtx = await RunStampValidationAsync(scope, freshPrincipal);
        Assert.Null(inactiveCtx.Principal);

        // 4. MustSetPassword == true -> rejected.
        var invited = await Stage2ATestHost.SeedUserAsync(
            scope, "invited@example.test", AppRole.OperationsStaff,
            OperationsDesignation.Operator, mustSetPassword: true, password: null);
        var invitedPrincipal = await factory.CreateAsync(invited);
        var mustSetCtx = await RunStampValidationAsync(scope, invitedPrincipal);
        Assert.Null(mustSetCtx.Principal);

        // 5. Driver with active fleet driver -> accepted; then deactivated fleet driver -> rejected.
        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverUser = await Stage2ATestHost.SeedUserAsync(scope, "drv@example.test", AppRole.Driver, driverId: driver.Id);
        var driverPrincipal = await factory.CreateAsync(driverUser);
        Assert.NotNull((await RunStampValidationAsync(scope, driverPrincipal)).Principal);

        driver.IsActive = false;
        await db.SaveChangesAsync();
        Assert.Null((await RunStampValidationAsync(scope, driverPrincipal)).Principal);

        // 6. Driver-role account with missing DriverId -> rejected.
        var unlinkedDriver = await Stage2ATestHost.SeedUserAsync(scope, "nodrv@example.test", AppRole.Driver, driverId: null);
        var unlinkedPrincipal = await factory.CreateAsync(unlinkedDriver);
        Assert.Null((await RunStampValidationAsync(scope, unlinkedPrincipal)).Principal);
    }
}

public class AuthFlowAndCsrfTests
{
    [Fact]
    public async Task Login_SucceedsForValidUser_IssuesAuthCookie_AndExcludesSensitiveFields()
    {
        using var sp = Stage2ATestHost.Build();
        using var scope = sp.CreateScope();
        var httpContext = Stage2ATestHost.AttachHttpContext(scope);
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();

        await Stage2ATestHost.SeedUserAsync(
            scope, "sup@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor);

        var result = await auth.LoginAsync(new LoginRequest("sup@example.test", Stage2ATestHost.StrongPassword));

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Data);
        Assert.Equal("sup@example.test", result.Data!.Email);
        Assert.Equal(AppRole.OperationsStaff, result.Data.Role);
        Assert.Equal(OperationsDesignation.Supervisor, result.Data.OperationsDesignation);
        Assert.Equal(UserRole.OperationsSupervisor, result.Data.EffectiveAlertRole);
        Assert.NotNull(result.Data.LastLoginAt);

        var setCookie = httpContext.Response.Headers.SetCookie.ToString();
        Assert.Contains("cubetwin.auth=", setCookie);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);

        // Ensure serialized JSON excludes sensitive fields.
        var json = JsonSerializer.Serialize(result.Data);
        Assert.DoesNotContain("PasswordHash", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SecurityStamp", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ConcurrencyStamp", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_RejectsInvalidPassword_UnknownEmail_Lockout_Inactive_MustSetPassword_AndBadDriver()
    {
        using var sp = Stage2ATestHost.Build();
        using var scope = sp.CreateScope();
        Stage2ATestHost.AttachHttpContext(scope);
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();

        await Stage2ATestHost.SeedUserAsync(scope, "user@example.test", AppRole.Administrator);
        await Stage2ATestHost.SeedUserAsync(scope, "inactive@example.test", AppRole.Administrator, isActive: false);
        await Stage2ATestHost.SeedUserAsync(
            scope, "invited@example.test", AppRole.OperationsStaff,
            OperationsDesignation.Operator, mustSetPassword: true, password: null);

        var inactiveDriver = Stage2ATestHost.SeedDriver(scope, active: false);
        await Stage2ATestHost.SeedUserAsync(scope, "inactivedrv@example.test", AppRole.Driver, driverId: inactiveDriver.Id);
        await Stage2ATestHost.SeedUserAsync(scope, "missingdrv@example.test", AppRole.Driver, driverId: Guid.NewGuid());

        // Unknown email and wrong password return identical generic 401 message.
        var unknown = await auth.LoginAsync(new LoginRequest("nobody@example.test", Stage2ATestHost.StrongPassword));
        var wrongPw = await auth.LoginAsync(new LoginRequest("user@example.test", "Wrong-Passw0rd-999!"));
        Assert.Equal(StatusCodes.Status401Unauthorized, unknown.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, wrongPw.StatusCode);
        Assert.Equal(unknown.ErrorDetail, wrongPw.ErrorDetail);

        // 4 more failed attempts trigger 5-attempt lockout (423).
        for (var i = 0; i < 3; i++)
            await auth.LoginAsync(new LoginRequest("user@example.test", "Wrong-Passw0rd-999!"));
        var fifth = await auth.LoginAsync(new LoginRequest("user@example.test", "Wrong-Passw0rd-999!"));
        Assert.Equal(StatusCodes.Status423Locked, fifth.StatusCode);

        // Even with the right password, locked-out account is rejected.
        var whileLocked = await auth.LoginAsync(new LoginRequest("user@example.test", Stage2ATestHost.StrongPassword));
        Assert.Equal(StatusCodes.Status423Locked, whileLocked.StatusCode);

        // Inactive user rejected.
        var inactiveRes = await auth.LoginAsync(new LoginRequest("inactive@example.test", Stage2ATestHost.StrongPassword));
        Assert.Equal(StatusCodes.Status403Forbidden, inactiveRes.StatusCode);

        // MustSetPassword user returns the same generic 401 as unknown email/wrong password (no enumeration).
        var invitedRes = await auth.LoginAsync(new LoginRequest("invited@example.test", Stage2ATestHost.StrongPassword));
        Assert.Equal(StatusCodes.Status401Unauthorized, invitedRes.StatusCode);
        Assert.Equal(unknown.ErrorDetail, invitedRes.ErrorDetail);

        // Drivers with inactive or missing fleet driver rejected.
        Assert.Equal(StatusCodes.Status403Forbidden,
            (await auth.LoginAsync(new LoginRequest("inactivedrv@example.test", Stage2ATestHost.StrongPassword))).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden,
            (await auth.LoginAsync(new LoginRequest("missingdrv@example.test", Stage2ATestHost.StrongPassword))).StatusCode);
    }

    [Fact]
    public async Task Logout_AndMe_WorkCorrectly()
    {
        using var sp = Stage2ATestHost.Build();
        using var scope = sp.CreateScope();
        var httpContext = Stage2ATestHost.AttachHttpContext(scope);
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();

        await Stage2ATestHost.SeedUserAsync(scope, "admin@example.test", AppRole.Administrator);
        var login = await auth.LoginAsync(new LoginRequest("admin@example.test", Stage2ATestHost.StrongPassword));
        Assert.True(login.Succeeded);

        var me = await auth.GetCurrentUserAsync(httpContext.User);
        Assert.True(me.Succeeded);
        Assert.Equal("admin@example.test", me.Data!.Email);
        Assert.Equal(AppRole.Administrator, me.Data.Role);

        await auth.LogoutAsync();
        Assert.False(httpContext.User.Identity?.IsAuthenticated ?? false);

        var meAfterLogout = await auth.GetCurrentUserAsync(httpContext.User);
        Assert.False(meAfterLogout.Succeeded);
        Assert.Equal(StatusCodes.Status401Unauthorized, meAfterLogout.StatusCode);
    }

    [Fact]
    public async Task CsrfEndpoint_IssuesReadableCookieAndToken_AndValidateCsrfEnforcesIt()
    {
        using var sp = Stage2ATestHost.Build();
        using var scope = sp.CreateScope();
        var httpContext = Stage2ATestHost.AttachHttpContext(scope);

        var controller = new AuthController(
            scope.ServiceProvider.GetRequiredService<IAuthService>(),
            scope.ServiceProvider.GetRequiredService<IAntiforgery>(),
            scope.ServiceProvider.GetRequiredService<IHostEnvironment>())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        var csrfResult = controller.GetCsrfToken();
        var ok = Assert.IsType<OkObjectResult>(csrfResult.Result);
        var payload = Assert.IsType<CsrfTokenResponse>(ok.Value);
        Assert.False(string.IsNullOrWhiteSpace(payload.Token));

        var cookies = httpContext.Response.Headers.SetCookie.ToArray();
        Assert.Contains(cookies, c => c!.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal) && !c.Contains("httponly", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(cookies, c => c!.StartsWith("cubetwin.antiforgery=", StringComparison.Ordinal) && c.Contains("httponly", StringComparison.OrdinalIgnoreCase));

        // Extract the HttpOnly antiforgery cookie value for the next request.
        var afCookieHeader = cookies.First(c => c!.StartsWith("cubetwin.antiforgery=", StringComparison.Ordinal))!;
        var afCookiePair = afCookieHeader.Split(';', 2)[0];

        // 1. Missing CSRF header -> 400 ProblemDetails.
        var missingCtx = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        missingCtx.Request.Headers.Cookie = afCookiePair;
        var missingFilterCtx = new AuthorizationFilterContext(
            new ActionContext(missingCtx, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>());
        await new ValidateCsrfAttribute().OnAuthorizationAsync(missingFilterCtx);
        var badMissing = Assert.IsType<BadRequestObjectResult>(missingFilterCtx.Result);
        Assert.IsType<ProblemDetails>(badMissing.Value);

        // 2. Invalid CSRF header -> 400 ProblemDetails.
        var invalidCtx = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        invalidCtx.Request.Headers.Cookie = afCookiePair;
        invalidCtx.Request.Headers[IdentityAuthConfiguration.CsrfHeaderName] = "invalid-token";
        var invalidFilterCtx = new AuthorizationFilterContext(
            new ActionContext(invalidCtx, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>());
        await new ValidateCsrfAttribute().OnAuthorizationAsync(invalidFilterCtx);
        Assert.IsType<BadRequestObjectResult>(invalidFilterCtx.Result);

        // 3. Valid CSRF cookie + header -> passes (Result remains null).
        var validCtx = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        validCtx.Request.Headers.Cookie = afCookiePair;
        validCtx.Request.Headers[IdentityAuthConfiguration.CsrfHeaderName] = payload.Token;
        var validFilterCtx = new AuthorizationFilterContext(
            new ActionContext(validCtx, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>());
        await new ValidateCsrfAttribute().OnAuthorizationAsync(validFilterCtx);
        Assert.Null(validFilterCtx.Result);

        // 4. Verify [ValidateCsrf] attribute is present on Login, Logout, and AcceptInvitation.
        Assert.NotNull(typeof(AuthController).GetMethod(nameof(AuthController.Login))!
            .GetCustomAttributes(typeof(ValidateCsrfAttribute), inherit: false).SingleOrDefault());
        Assert.NotNull(typeof(AuthController).GetMethod(nameof(AuthController.Logout))!
            .GetCustomAttributes(typeof(ValidateCsrfAttribute), inherit: false).SingleOrDefault());
        Assert.NotNull(typeof(AuthController).GetMethod(nameof(AuthController.AcceptInvitation))!
            .GetCustomAttributes(typeof(ValidateCsrfAttribute), inherit: false).SingleOrDefault());
    }

    [Fact]
    public async Task Login_RefreshesCsrfTokenForAuthenticatedPrincipal_AndLogoutValidatesIt()
    {
        using var sp = Stage2ATestHost.Build();
        using var scope = sp.CreateScope();
        var authService = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var antiforgery = scope.ServiceProvider.GetRequiredService<IAntiforgery>();
        var env = scope.ServiceProvider.GetRequiredService<IHostEnvironment>();

        await Stage2ATestHost.SeedUserAsync(scope, "csrf.handoff@example.test", AppRole.Administrator);

        // Step 1: Anonymous GET /api/auth/csrf issues the initial antiforgery cookie + request token.
        var csrfHttpContext = Stage2ATestHost.AttachHttpContext(scope);
        var csrfController = new AuthController(authService, antiforgery, env)
        {
            ControllerContext = new ControllerContext { HttpContext = csrfHttpContext }
        };
        var initialCsrfPayload = Assert.IsType<CsrfTokenResponse>(
            Assert.IsType<OkObjectResult>(csrfController.GetCsrfToken().Result).Value);
        var afCookiePair = csrfHttpContext.Response.Headers.SetCookie
            .First(c => c!.StartsWith("cubetwin.antiforgery=", StringComparison.Ordinal))!
            .Split(';', 2)[0];

        // Step 2: POST /api/auth/login with valid anonymous CSRF succeeds, updates HttpContext.User,
        // and issues a refreshed XSRF-TOKEN cookie bound to the newly authenticated principal.
        var loginHttpContext = Stage2ATestHost.AttachHttpContext(scope);
        loginHttpContext.Request.Headers.Cookie = afCookiePair;
        loginHttpContext.Request.Headers[IdentityAuthConfiguration.CsrfHeaderName] = initialCsrfPayload.Token;

        var loginCsrfCtx = new AuthorizationFilterContext(
            new ActionContext(loginHttpContext, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>());
        await new ValidateCsrfAttribute().OnAuthorizationAsync(loginCsrfCtx);
        Assert.Null(loginCsrfCtx.Result);

        var loginController = new AuthController(authService, antiforgery, env)
        {
            ControllerContext = new ControllerContext { HttpContext = loginHttpContext }
        };
        var loginAction = await loginController.Login(
            new LoginRequest("csrf.handoff@example.test", Stage2ATestHost.StrongPassword),
            CancellationToken.None);
        Assert.IsType<OkObjectResult>(loginAction.Result);
        Assert.True(loginHttpContext.User.Identity?.IsAuthenticated);
        Assert.Equal("csrf.handoff@example.test", loginHttpContext.User.FindFirstValue(ClaimTypes.Email));

        var loginSetCookies = loginHttpContext.Response.Headers.SetCookie.ToArray();
        var refreshedXsrfHeader = loginSetCookies.Last(c => c!.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal))!;
        Assert.DoesNotContain("httponly", refreshedXsrfHeader, StringComparison.OrdinalIgnoreCase);
        var refreshedToken = Uri.UnescapeDataString(refreshedXsrfHeader.Split(';', 2)[0]["XSRF-TOKEN=".Length..]);
        Assert.False(string.IsNullOrWhiteSpace(refreshedToken));

        // Step 3: Authenticated POST /api/auth/logout accepts the refreshed XSRF-TOKEN,
        // while missing or invalid tokens are rejected with 400 ProblemDetails.
        var logoutMissingCtx = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
            User = loginHttpContext.User
        };
        logoutMissingCtx.Request.Headers.Cookie = afCookiePair;
        var logoutMissingFilter = new AuthorizationFilterContext(
            new ActionContext(logoutMissingCtx, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>());
        await new ValidateCsrfAttribute().OnAuthorizationAsync(logoutMissingFilter);
        Assert.IsType<BadRequestObjectResult>(logoutMissingFilter.Result);

        var logoutInvalidCtx = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
            User = loginHttpContext.User
        };
        logoutInvalidCtx.Request.Headers.Cookie = afCookiePair;
        logoutInvalidCtx.Request.Headers[IdentityAuthConfiguration.CsrfHeaderName] = "invalid-token";
        var logoutInvalidFilter = new AuthorizationFilterContext(
            new ActionContext(logoutInvalidCtx, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>());
        await new ValidateCsrfAttribute().OnAuthorizationAsync(logoutInvalidFilter);
        Assert.IsType<BadRequestObjectResult>(logoutInvalidFilter.Result);

        var logoutValidCtx = Stage2ATestHost.AttachHttpContext(scope);
        logoutValidCtx.User = loginHttpContext.User;
        logoutValidCtx.Request.Headers.Cookie = afCookiePair;
        logoutValidCtx.Request.Headers[IdentityAuthConfiguration.CsrfHeaderName] = refreshedToken;
        var logoutValidFilter = new AuthorizationFilterContext(
            new ActionContext(logoutValidCtx, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>());
        await new ValidateCsrfAttribute().OnAuthorizationAsync(logoutValidFilter);
        Assert.Null(logoutValidFilter.Result);

        var logoutController = new AuthController(authService, antiforgery, env)
        {
            ControllerContext = new ControllerContext { HttpContext = logoutValidCtx }
        };
        var logoutResult = await logoutController.Logout();
        Assert.IsType<OkObjectResult>(logoutResult.Result);
        Assert.False(logoutValidCtx.User.Identity?.IsAuthenticated ?? false);
    }

    [Fact]
    public async Task Invitation_ValidateAndAccept_SetsPassword_ClearsFlag_AndPreventsReuse()
    {
        using var sp = Stage2ATestHost.Build();
        using var scope = sp.CreateScope();
        Stage2ATestHost.AttachHttpContext(scope);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();

        var invited = await Stage2ATestHost.SeedUserAsync(
            scope, "new.op@example.test", AppRole.OperationsStaff,
            OperationsDesignation.Operator, mustSetPassword: true, password: null);

        var token = await users.GenerateUserTokenAsync(
            invited, TokenOptions.DefaultProvider, AuthTokenPurposes.AccountInvitation);

        // Validate succeeds for valid token.
        var validateOk = await auth.ValidateInvitationAsync(new ValidateInvitationRequest("new.op@example.test", token));
        Assert.True(validateOk.Succeeded);
        Assert.True(validateOk.Data!.Valid);

        // Invalid token and unknown email return identical generic 400.
        var badToken = await auth.ValidateInvitationAsync(new ValidateInvitationRequest("new.op@example.test", "bogus"));
        var badEmail = await auth.ValidateInvitationAsync(new ValidateInvitationRequest("missing@example.test", token));
        Assert.Equal(StatusCodes.Status400BadRequest, badToken.StatusCode);
        Assert.Equal(StatusCodes.Status400BadRequest, badEmail.StatusCode);
        Assert.Equal(badToken.ErrorDetail, badEmail.ErrorDetail);

        // Weak password is rejected without clearing MustSetPassword.
        var weak = await auth.AcceptInvitationAsync(new AcceptInvitationRequest("new.op@example.test", token, "short"));
        Assert.False(weak.Succeeded);
        Assert.True((await users.FindByEmailAsync("new.op@example.test"))!.MustSetPassword);

        // Strong password succeeds, clears MustSetPassword, confirms email, rotates SecurityStamp.
        var stampBefore = invited.SecurityStamp;
        var accepted = await auth.AcceptInvitationAsync(
            new AcceptInvitationRequest("new.op@example.test", token, Stage2ATestHost.StrongPassword));
        Assert.True(accepted.Succeeded);

        var reloaded = (await users.FindByEmailAsync("new.op@example.test"))!;
        Assert.False(reloaded.MustSetPassword);
        Assert.True(reloaded.EmailConfirmed);
        Assert.NotEqual(stampBefore, reloaded.SecurityStamp);

        // Reusing the token is rejected.
        var reuse = await auth.AcceptInvitationAsync(
            new AcceptInvitationRequest("new.op@example.test", token, "Another-Strong-Passw0rd!"));
        Assert.False(reuse.Succeeded);
        Assert.Equal(StatusCodes.Status400BadRequest, reuse.StatusCode);

        // User can now log in with the new password.
        var login = await auth.LoginAsync(new LoginRequest("new.op@example.test", Stage2ATestHost.StrongPassword));
        Assert.True(login.Succeeded);
    }

    [Fact]
    public async Task Invitation_ExpiredToken_IsRejected()
    {
        using var sp = Stage2ATestHost.Build(tokenLifespan: TimeSpan.FromMilliseconds(1));
        using var scope = sp.CreateScope();
        Stage2ATestHost.AttachHttpContext(scope);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();

        var invited = await Stage2ATestHost.SeedUserAsync(
            scope, "expiring@example.test", AppRole.Administrator,
            mustSetPassword: true, password: null);

        var token = await users.GenerateUserTokenAsync(
            invited, TokenOptions.DefaultProvider, AuthTokenPurposes.AccountInvitation);

        await Task.Delay(50);

        var validate = await auth.ValidateInvitationAsync(new ValidateInvitationRequest("expiring@example.test", token));
        Assert.False(validate.Succeeded);
        Assert.Equal(StatusCodes.Status400BadRequest, validate.StatusCode);

        var accept = await auth.AcceptInvitationAsync(
            new AcceptInvitationRequest("expiring@example.test", token, Stage2ATestHost.StrongPassword));
        Assert.False(accept.Succeeded);
        Assert.Equal(StatusCodes.Status400BadRequest, accept.StatusCode);
    }
}
