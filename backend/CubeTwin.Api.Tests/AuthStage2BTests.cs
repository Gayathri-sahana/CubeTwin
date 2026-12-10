using System.Text.Json;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace CubeTwin.Api.Tests;

// NOTE: These Stage 2B tests run against EF Core InMemory and in-process ASP.NET Core services.
// They verify AdminUserService, AdminUsersController attributes/authorization, invitation lifecycle,
// role/designation transitions, last-active-Admin protection, and DriverService.DeactivateAsync
// SecurityStamp rotation. PostgreSQL advisory locks and concurrent DB unique-index races remain
// unverified until run against a disposable PostgreSQL database.

internal static class Stage2BTestHost
{
    public static ServiceProvider Build(string? environmentName = null)
    {
        var dbName = Guid.NewGuid().ToString();
        var env = new FakeHostEnvironment { EnvironmentName = environmentName ?? Environments.Development };
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(env);
        services.AddHttpContextAccessor();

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
        services.Configure<DataProtectionTokenProviderOptions>(o =>
        {
            o.TokenLifespan = IdentityAuthConfiguration.InvitationTokenLifespan;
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
        services.AddScoped<IAdminUserService, AdminUserService>();
        services.AddScoped<IDriverService, DriverService>();

        return services.BuildServiceProvider();
    }

    public static string ExtractTokenFromFragmentUrl(string invitationUrl)
    {
        var hashIndex = invitationUrl.IndexOf('#');
        Assert.True(hashIndex >= 0, $"Expected URL fragment in '{invitationUrl}'.");
        var fragment = invitationUrl[(hashIndex + 1)..];
        foreach (var part in fragment.Split('&'))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0] == "token")
                return Uri.UnescapeDataString(kv[1]);
        }
        throw new Xunit.Sdk.XunitException($"Token not found in fragment '{invitationUrl}'.");
    }
}

public class AdminUsersAuthorizationAndAttributesTests
{
    [Fact]
    public async Task AdminUsersController_RequiresAdminOnly_AndProtectsAllMutationsWithCsrf()
    {
        var authorizeAttr = typeof(AdminUsersController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: false)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();
        Assert.NotNull(authorizeAttr);
        Assert.Equal(AuthPolicies.AdminOnly, authorizeAttr!.Policy);

        foreach (var methodName in new[]
        {
            nameof(AdminUsersController.Invite),
            nameof(AdminUsersController.ResendInvite),
            nameof(AdminUsersController.RevokeInvite),
            nameof(AdminUsersController.Update),
            nameof(AdminUsersController.Activate),
            nameof(AdminUsersController.Deactivate)
        })
        {
            var method = typeof(AdminUsersController).GetMethod(methodName);
            Assert.NotNull(method);
            Assert.NotNull(method!.GetCustomAttributes(typeof(ValidateCsrfAttribute), inherit: false).SingleOrDefault());
        }

        // Verify AdminOnly policy allows Administrator and rejects Supervisor, Operator, Driver.
        using var sp = Stage2BTestHost.Build();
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
        var driverPrincipal = await factory.CreateAsync(
            await Stage2ATestHost.SeedUserAsync(scope, "drv@example.test", AppRole.Driver, driverId: driver.Id));

        Assert.True((await authz.AuthorizeAsync(admin, AuthPolicies.AdminOnly)).Succeeded);
        Assert.False((await authz.AuthorizeAsync(supervisor, AuthPolicies.AdminOnly)).Succeeded);
        Assert.False((await authz.AuthorizeAsync(op, AuthPolicies.AdminOnly)).Succeeded);
        Assert.False((await authz.AuthorizeAsync(driverPrincipal, AuthPolicies.AdminOnly)).Succeeded);
    }
}

public class AdminUserInvitationAndLifecycleTests
{
    [Fact]
    public async Task InviteUser_CreatesAllSupportedRoles_WithoutPassword_AndWorksWithStage2AAccept()
    {
        using var sp = Stage2BTestHost.Build(Environments.Development);
        using var scope = sp.CreateScope();
        Stage2ATestHost.AttachHttpContext(scope);
        var adminUsers = scope.ServiceProvider.GetRequiredService<IAdminUserService>();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var driver = Stage2ATestHost.SeedDriver(scope, active: true);

        var adminInvite = await adminUsers.InviteUserAsync(new InviteUserRequest("inv.admin@example.test", AppRole.Administrator));
        var supInvite = await adminUsers.InviteUserAsync(new InviteUserRequest("inv.sup@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor));
        var opInvite = await adminUsers.InviteUserAsync(new InviteUserRequest("inv.op@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator));
        var drvInvite = await adminUsers.InviteUserAsync(new InviteUserRequest("inv.drv@example.test", AppRole.Driver, null, driver.Id));

        foreach (var res in new[] { adminInvite, supInvite, opInvite, drvInvite })
        {
            Assert.True(res.Succeeded, res.ErrorDetail);
            Assert.Equal(StatusCodes.Status201Created, res.StatusCode);
            Assert.True(res.Data!.User.MustSetPassword);
            Assert.True(res.Data.User.IsActive);
            Assert.NotNull(res.Data.InvitationUrl);
            Assert.StartsWith("/accept-invite#", res.Data.InvitationUrl);
            Assert.DoesNotContain("?token=", res.Data.InvitationUrl);
        }

        // No password hash created for invited accounts.
        var invitedEntity = (await users.FindByEmailAsync("inv.drv@example.test"))!;
        Assert.Null(invitedEntity.PasswordHash);
        Assert.Equal(driver.Id, invitedEntity.DriverId);

        // Pending account cannot log in before accepting invitation.
        var loginBeforeAccept = await auth.LoginAsync(new LoginRequest("inv.drv@example.test", Stage2ATestHost.StrongPassword));
        Assert.False(loginBeforeAccept.Succeeded);
        Assert.Equal(StatusCodes.Status401Unauthorized, loginBeforeAccept.StatusCode);

        // Token from fragment URL validates and accepts via Stage 2A AuthService.
        var token = Stage2BTestHost.ExtractTokenFromFragmentUrl(drvInvite.Data!.InvitationUrl!);
        Assert.True((await auth.ValidateInvitationAsync(new ValidateInvitationRequest("inv.drv@example.test", token))).Succeeded);
        Assert.True((await auth.AcceptInvitationAsync(new AcceptInvitationRequest("inv.drv@example.test", token, Stage2ATestHost.StrongPassword))).Succeeded);

        // User can now log in.
        Assert.True((await auth.LoginAsync(new LoginRequest("inv.drv@example.test", Stage2ATestHost.StrongPassword))).Succeeded);
    }

    [Fact]
    public async Task InviteUser_DoesNotReturnInvitationUrlInProduction()
    {
        using var sp = Stage2BTestHost.Build(Environments.Production);
        using var scope = sp.CreateScope();
        var adminUsers = scope.ServiceProvider.GetRequiredService<IAdminUserService>();

        var res = await adminUsers.InviteUserAsync(new InviteUserRequest("prod.user@example.test", AppRole.Administrator));
        Assert.True(res.Succeeded);
        Assert.Null(res.Data!.InvitationUrl);
    }

    [Fact]
    public async Task InviteUser_RejectsDuplicateEmail_InvalidCombinations_AndInvalidDriverLinks()
    {
        using var sp = Stage2BTestHost.Build();
        using var scope = sp.CreateScope();
        var adminUsers = scope.ServiceProvider.GetRequiredService<IAdminUserService>();

        var activeDriver = Stage2ATestHost.SeedDriver(scope, active: true);
        var inactiveDriver = Stage2ATestHost.SeedDriver(scope, active: false);

        // Duplicate email -> 409.
        Assert.True((await adminUsers.InviteUserAsync(new InviteUserRequest("dup@example.test", AppRole.Administrator))).Succeeded);
        var dup = await adminUsers.InviteUserAsync(new InviteUserRequest("DUP@example.test", AppRole.Administrator));
        Assert.False(dup.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, dup.StatusCode);

        // Invalid role/designation combinations -> 400.
        Assert.Equal(StatusCodes.Status400BadRequest,
            (await adminUsers.InviteUserAsync(new InviteUserRequest("bad1@example.test", AppRole.Administrator, OperationsDesignation.Supervisor))).StatusCode);
        Assert.Equal(StatusCodes.Status400BadRequest,
            (await adminUsers.InviteUserAsync(new InviteUserRequest("bad2@example.test", AppRole.OperationsStaff, null))).StatusCode);
        Assert.Equal(StatusCodes.Status400BadRequest,
            (await adminUsers.InviteUserAsync(new InviteUserRequest("bad3@example.test", AppRole.Driver, null, null))).StatusCode);

        // Missing or inactive driver -> 400.
        Assert.Equal(StatusCodes.Status400BadRequest,
            (await adminUsers.InviteUserAsync(new InviteUserRequest("missing.drv@example.test", AppRole.Driver, null, Guid.NewGuid()))).StatusCode);
        Assert.Equal(StatusCodes.Status400BadRequest,
            (await adminUsers.InviteUserAsync(new InviteUserRequest("inactive.drv@example.test", AppRole.Driver, null, inactiveDriver.Id))).StatusCode);

        // Already-linked driver -> 409.
        Assert.True((await adminUsers.InviteUserAsync(new InviteUserRequest("drv1@example.test", AppRole.Driver, null, activeDriver.Id))).Succeeded);
        var secondDriverLogin = await adminUsers.InviteUserAsync(new InviteUserRequest("drv2@example.test", AppRole.Driver, null, activeDriver.Id));
        Assert.False(secondDriverLogin.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, secondDriverLogin.StatusCode);
    }

    [Fact]
    public async Task ResendAndRevokeInvitation_InvalidateOldTokens_AndPreserveUserRecord()
    {
        using var sp = Stage2BTestHost.Build(Environments.Development);
        using var scope = sp.CreateScope();
        Stage2ATestHost.AttachHttpContext(scope);
        var adminUsers = scope.ServiceProvider.GetRequiredService<IAdminUserService>();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

        var actor = await Stage2ATestHost.SeedUserAsync(scope, "actor.admin@example.test", AppRole.Administrator);
        var invited = await adminUsers.InviteUserAsync(new InviteUserRequest("pending@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator));
        var token1 = Stage2BTestHost.ExtractTokenFromFragmentUrl(invited.Data!.InvitationUrl!);

        // Resend invalidates token1 and issues working token2.
        var resent = await adminUsers.ResendInvitationAsync(invited.Data.User.Id);
        Assert.True(resent.Succeeded);
        var token2 = Stage2BTestHost.ExtractTokenFromFragmentUrl(resent.Data!.InvitationUrl!);
        Assert.NotEqual(token1, token2);

        Assert.False((await auth.ValidateInvitationAsync(new ValidateInvitationRequest("pending@example.test", token1))).Succeeded);
        Assert.True((await auth.ValidateInvitationAsync(new ValidateInvitationRequest("pending@example.test", token2))).Succeeded);

        // Revoke disables account, invalidates token2, and does NOT delete the user record.
        var revoked = await adminUsers.RevokeInvitationAsync(invited.Data.User.Id, actor.Id);
        Assert.True(revoked.Succeeded);
        Assert.False(revoked.Data!.IsActive);
        Assert.True(revoked.Data.MustSetPassword);
        Assert.True(await db.Users.AnyAsync(u => u.Id == invited.Data.User.Id));

        Assert.False((await auth.ValidateInvitationAsync(new ValidateInvitationRequest("pending@example.test", token2))).Succeeded);
        Assert.False((await auth.AcceptInvitationAsync(new AcceptInvitationRequest("pending@example.test", token2, Stage2ATestHost.StrongPassword))).Succeeded);

        // Already-accepted user cannot resend or revoke.
        var activeOp = await Stage2ATestHost.SeedUserAsync(scope, "active.op@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator);
        Assert.Equal(StatusCodes.Status409Conflict, (await adminUsers.ResendInvitationAsync(activeOp.Id)).StatusCode);
        Assert.Equal(StatusCodes.Status409Conflict, (await adminUsers.RevokeInvitationAsync(activeOp.Id, actor.Id)).StatusCode);
    }

    [Fact]
    public async Task ListAndDetail_SupportFiltering_AndNeverExposeSensitiveFields()
    {
        using var sp = Stage2BTestHost.Build();
        using var scope = sp.CreateScope();
        var adminUsers = scope.ServiceProvider.GetRequiredService<IAdminUserService>();

        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var admin = await Stage2ATestHost.SeedUserAsync(scope, "alpha.admin@example.test", AppRole.Administrator);
        await adminUsers.InviteUserAsync(new InviteUserRequest("beta.driver@example.test", AppRole.Driver, null, driver.Id));

        var all = await adminUsers.GetUsersAsync(new AdminUserQueryParameters());
        Assert.Equal(2, all.TotalCount);

        var pendingDrivers = await adminUsers.GetUsersAsync(new AdminUserQueryParameters
        {
            Role = AppRole.Driver,
            PendingInvitation = true,
            Search = "beta"
        });
        Assert.Single(pendingDrivers.Items);
        Assert.Equal(driver.DriverCode, pendingDrivers.Items[0].DriverCode);

        var detail = await adminUsers.GetUserByIdAsync(admin.Id);
        Assert.True(detail.Succeeded);

        var listJson = JsonSerializer.Serialize(all);
        var detailJson = JsonSerializer.Serialize(detail.Data);
        foreach (var json in new[] { listJson, detailJson })
        {
            Assert.DoesNotContain("PasswordHash", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SecurityStamp", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ConcurrencyStamp", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("InvitationUrl", json, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task UpdateUser_HandlesRoleDesignationDriverTransitions_AndRotatesSecurityStamp()
    {
        using var sp = Stage2BTestHost.Build();
        using var scope = sp.CreateScope();
        var adminUsers = scope.ServiceProvider.GetRequiredService<IAdminUserService>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var actor = await Stage2ATestHost.SeedUserAsync(scope, "actor@example.test", AppRole.Administrator);
        var driver1 = Stage2ATestHost.SeedDriver(scope, active: true);
        var driver2 = Stage2ATestHost.SeedDriver(scope, active: true);
        await Stage2ATestHost.SeedUserAsync(scope, "taken.drv@example.test", AppRole.Driver, driverId: driver2.Id);

        var target = await Stage2ATestHost.SeedUserAsync(
            scope, "staff@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor);

        // 1. Designation change (Supervisor -> Operator) rotates SecurityStamp.
        var stamp0 = target.SecurityStamp;
        var toOp = await adminUsers.UpdateUserAsync(
            target.Id, new UpdateUserAccountRequest(AppRole.OperationsStaff, OperationsDesignation.Operator), actor.Id);
        Assert.True(toOp.Succeeded);
        Assert.Equal(OperationsDesignation.Operator, toOp.Data!.OperationsDesignation);
        Assert.NotEqual(stamp0, (await users.FindByIdAsync(target.Id.ToString()))!.SecurityStamp);

        // 2. Non-Driver -> Driver links active driver and clears designation.
        var toDrv = await adminUsers.UpdateUserAsync(
            target.Id, new UpdateUserAccountRequest(AppRole.Driver, null, driver1.Id), actor.Id);
        Assert.True(toDrv.Succeeded);
        Assert.Equal(AppRole.Driver, toDrv.Data!.Role);
        Assert.Equal(driver1.Id, toDrv.Data.DriverId);
        Assert.Null(toDrv.Data.OperationsDesignation);

        // 3. Relinking to an already-claimed driver -> 409 Conflict.
        var dupDrv = await adminUsers.UpdateUserAsync(
            target.Id, new UpdateUserAccountRequest(AppRole.Driver, null, driver2.Id), actor.Id);
        Assert.False(dupDrv.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, dupDrv.StatusCode);

        // 4. Driver -> Administrator clears DriverId and updates email via UpdateEmailAsync.
        var toAdmin = await adminUsers.UpdateUserAsync(
            target.Id,
            new UpdateUserAccountRequest(AppRole.Administrator, null, null, Email: "promoted.admin@example.test"),
            actor.Id);
        Assert.True(toAdmin.Succeeded);
        Assert.Equal(AppRole.Administrator, toAdmin.Data!.Role);
        Assert.Null(toAdmin.Data.DriverId);
        Assert.Equal("promoted.admin@example.test", toAdmin.Data.Email);
        var reloaded = (await users.FindByIdAsync(target.Id.ToString()))!;
        Assert.Equal("promoted.admin@example.test", reloaded.UserName);
    }

    [Fact]
    public async Task ActivationDeactivation_ProtectsSelfAndLastActiveAdmin_AndPreservesMustSetPassword()
    {
        using var sp = Stage2BTestHost.Build();
        using var scope = sp.CreateScope();
        Stage2ATestHost.AttachHttpContext(scope);
        var adminUsers = scope.ServiceProvider.GetRequiredService<IAdminUserService>();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var onlyActiveAdmin = await Stage2ATestHost.SeedUserAsync(scope, "sole.admin@example.test", AppRole.Administrator);
        // A pending invited admin must NOT count as a backup active Administrator.
        var pendingAdmin = await adminUsers.InviteUserAsync(new InviteUserRequest("pending.admin@example.test", AppRole.Administrator));
        Assert.True(pendingAdmin.Succeeded);

        // Self-deactivation rejected.
        Assert.Equal(StatusCodes.Status409Conflict,
            (await adminUsers.DeactivateUserAsync(onlyActiveAdmin.Id, onlyActiveAdmin.Id)).StatusCode);

        // Another caller cannot deactivate or demote the last active usable Administrator.
        Assert.Equal(StatusCodes.Status409Conflict,
            (await adminUsers.DeactivateUserAsync(onlyActiveAdmin.Id, pendingAdmin.Data!.User.Id)).StatusCode);
        Assert.Equal(StatusCodes.Status409Conflict,
            (await adminUsers.UpdateUserAsync(
                onlyActiveAdmin.Id,
                new UpdateUserAccountRequest(AppRole.OperationsStaff, OperationsDesignation.Supervisor),
                pendingAdmin.Data.User.Id)).StatusCode);

        // Once a second usable active Administrator exists, deactivating one succeeds and rotates SecurityStamp.
        var secondAdmin = await Stage2ATestHost.SeedUserAsync(scope, "second.admin@example.test", AppRole.Administrator);
        var stampBefore = secondAdmin.SecurityStamp;

        var deactivated = await adminUsers.DeactivateUserAsync(secondAdmin.Id, onlyActiveAdmin.Id);
        Assert.True(deactivated.Succeeded);
        Assert.False(deactivated.Data!.IsActive);
        Assert.NotEqual(stampBefore, (await users.FindByIdAsync(secondAdmin.Id.ToString()))!.SecurityStamp);

        // Revoking then re-activating a pending account preserves MustSetPassword = true (still cannot log in).
        Assert.True((await adminUsers.RevokeInvitationAsync(pendingAdmin.Data.User.Id, onlyActiveAdmin.Id)).Succeeded);
        var reactivated = await adminUsers.ActivateUserAsync(pendingAdmin.Data.User.Id);
        Assert.True(reactivated.Succeeded);
        Assert.True(reactivated.Data!.IsActive);
        Assert.True(reactivated.Data.MustSetPassword);

        var loginAttempt = await auth.LoginAsync(new LoginRequest("pending.admin@example.test", Stage2ATestHost.StrongPassword));
        Assert.False(loginAttempt.Succeeded);
        Assert.Equal(StatusCodes.Status401Unauthorized, loginAttempt.StatusCode);
    }
}

public class DriverDeactivationHookTests
{
    [Fact]
    public async Task DeactivateDriver_WithNoLinkedLogin_SucceedsAndLeavesUnrelatedUsersUntouched()
    {
        using var sp = Stage2BTestHost.Build();
        using var scope = sp.CreateScope();
        var driverService = scope.ServiceProvider.GetRequiredService<IDriverService>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var unrelated = await Stage2ATestHost.SeedUserAsync(scope, "admin@example.test", AppRole.Administrator);
        var unrelatedStamp = unrelated.SecurityStamp;
        var driver = Stage2ATestHost.SeedDriver(scope, active: true);

        var result = await driverService.DeactivateAsync(driver.Id);
        Assert.True(result.Succeeded);
        Assert.False(result.Value!.IsActive);
        Assert.Equal(unrelatedStamp, (await users.FindByIdAsync(unrelated.Id.ToString()))!.SecurityStamp);
    }

    [Fact]
    public async Task DeactivateDriver_WithActiveLinkedLogin_RotatesSecurityStamp_AndBlocksSignIn()
    {
        using var sp = Stage2BTestHost.Build();
        using var scope = sp.CreateScope();
        var driverService = scope.ServiceProvider.GetRequiredService<IDriverService>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();

        var unrelated = await Stage2ATestHost.SeedUserAsync(scope, "op@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator);
        var unrelatedStamp = unrelated.SecurityStamp;

        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverUser = await Stage2ATestHost.SeedUserAsync(scope, "drv@example.test", AppRole.Driver, driverId: driver.Id);
        var originalStamp = driverUser.SecurityStamp;

        Assert.True(await rules.CanSignInAsync(driverUser));

        var result = await driverService.DeactivateAsync(driver.Id);
        Assert.True(result.Succeeded);

        var reloaded = (await users.FindByIdAsync(driverUser.Id.ToString()))!;
        Assert.NotEqual(originalStamp, reloaded.SecurityStamp);
        Assert.True(reloaded.IsActive); // Login account is preserved, not deleted.
        Assert.False(await rules.CanSignInAsync(reloaded));
        Assert.Equal(unrelatedStamp, (await users.FindByIdAsync(unrelated.Id.ToString()))!.SecurityStamp);

        // Repeated deactivation is idempotent and does not rotate again.
        var stampAfterFirst = reloaded.SecurityStamp;
        var repeated = await driverService.DeactivateAsync(driver.Id);
        Assert.True(repeated.Succeeded);
        Assert.Equal(stampAfterFirst, (await users.FindByIdAsync(driverUser.Id.ToString()))!.SecurityStamp);
    }

    [Fact]
    public async Task DeactivateDriver_WithAlreadyInactiveLogin_AndWithActiveTruckAssignmentFailure()
    {
        using var sp = Stage2BTestHost.Build();
        using var scope = sp.CreateScope();
        var driverService = scope.ServiceProvider.GetRequiredService<IDriverService>();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        // 1. Linked user is already inactive -> deactivating driver succeeds cleanly and rotates stamp.
        var driver1 = Stage2ATestHost.SeedDriver(scope, active: true);
        var inactiveUser = await Stage2ATestHost.SeedUserAsync(
            scope, "inactive.drv@example.test", AppRole.Driver, driverId: driver1.Id, isActive: false);
        var stamp1 = inactiveUser.SecurityStamp;

        var res1 = await driverService.DeactivateAsync(driver1.Id);
        Assert.True(res1.Succeeded);
        Assert.NotEqual(stamp1, (await users.FindByIdAsync(inactiveUser.Id.ToString()))!.SecurityStamp);

        // 2. Driver with an active truck assignment cannot be deactivated -> 409, driver stays active, stamp unchanged.
        var driver2 = Stage2ATestHost.SeedDriver(scope, active: true);
        var activeUser = await Stage2ATestHost.SeedUserAsync(
            scope, "assigned.drv@example.test", AppRole.Driver, driverId: driver2.Id, isActive: true);
        var stamp2 = activeUser.SecurityStamp;

        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-99",
            RegistrationNumber = "REG-99",
            TruckType = "Box",
            Length = 6m,
            Width = 2.4m,
            Height = 2.4m,
            MaxWeightCapacity = 5000m,
            Status = TruckStatus.Available
        };
        db.Trucks.Add(truck);
        db.DriverAssignments.Add(new DriverAssignment
        {
            Id = Guid.NewGuid(),
            DriverId = driver2.Id,
            TruckId = truck.Id,
            IsActive = true,
            AssignedAtUtc = DateTime.UtcNow,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var conflict = await driverService.DeactivateAsync(driver2.Id);
        Assert.False(conflict.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.Error!.Status);
        Assert.True((await db.Drivers.AsNoTracking().SingleAsync(d => d.Id == driver2.Id)).IsActive);
        Assert.Equal(stamp2, (await users.FindByIdAsync(activeUser.Id.ToString()))!.SecurityStamp);
    }
}
