using System.Reflection;
using System.Security.Claims;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.Data.Migrations;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace CubeTwin.Api.Tests;

// NOTE: These Stage 2C tests run against EF Core InMemory and in-process ASP.NET Core services.
// They verify controller RBAC policies, Driver Portal server-side isolation, per-user notification
// read status, role-filter spoofing protection, and EF Core model/snapshot consistency.
// PostgreSQL-specific ON CONFLICT DO NOTHING concurrency and backfill SQL remain unverified until
// run against a disposable PostgreSQL database.

internal static class Stage2CTestHost
{
    public static ServiceProvider Build()
    {
        var dbName = Guid.NewGuid().ToString();
        var env = new FakeHostEnvironment { EnvironmentName = Environments.Development };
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

        services.AddAuthorization(AuthPolicies.Configure);

        services.AddScoped<LoginAccountRules>();
        services.AddScoped<IAlertService, AlertService>();
        services.AddScoped<IDriverService, DriverService>();
        services.AddScoped<IDriverPortalService, DriverPortalService>();

        return services.BuildServiceProvider();
    }
}

public class Stage2CRbacMatrixTests
{
    private static async Task<bool> IsAuthorizedForActionAsync(
        IAuthorizationService authz,
        ClaimsPrincipal principal,
        Type controllerType,
        string actionName)
    {
        var method = controllerType.GetMethod(actionName, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"Method {controllerType.Name}.{actionName} not found.");

        if (method.GetCustomAttributes<AllowAnonymousAttribute>(inherit: true).Any() ||
            controllerType.GetCustomAttributes<AllowAnonymousAttribute>(inherit: true).Any())
        {
            return true;
        }

        var authorizeAttrs = controllerType.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .Concat(method.GetCustomAttributes<AuthorizeAttribute>(inherit: true))
            .ToList();

        Assert.NotEmpty(authorizeAttrs);

        if (!(principal.Identity?.IsAuthenticated ?? false))
            return false;

        foreach (var attr in authorizeAttrs)
        {
            if (!string.IsNullOrWhiteSpace(attr.Policy))
            {
                var res = await authz.AuthorizeAsync(principal, attr.Policy);
                if (!res.Succeeded) return false;
            }
        }

        return true;
    }

    [Fact]
    public async Task OperationalControllers_EnforceAgreedRoleAndDesignationMatrix()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var authz = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        var admin = await factory.CreateAsync(
            await Stage2ATestHost.SeedUserAsync(scope, "admin@example.test", AppRole.Administrator));
        var supervisor = await factory.CreateAsync(
            await Stage2ATestHost.SeedUserAsync(scope, "sup@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor));
        var op = await factory.CreateAsync(
            await Stage2ATestHost.SeedUserAsync(scope, "op@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator));
        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverPrincipal = await factory.CreateAsync(
            await Stage2ATestHost.SeedUserAsync(scope, "drv@example.test", AppRole.Driver, driverId: driver.Id));

        // HealthController is AllowAnonymous.
        Assert.True(await IsAuthorizedForActionAsync(authz, anonymous, typeof(HealthController), nameof(HealthController.Get)));

        // Admin-only User Management.
        Assert.True(await IsAuthorizedForActionAsync(authz, admin, typeof(AdminUsersController), nameof(AdminUsersController.Invite)));
        Assert.False(await IsAuthorizedForActionAsync(authz, supervisor, typeof(AdminUsersController), nameof(AdminUsersController.Invite)));
        Assert.False(await IsAuthorizedForActionAsync(authz, op, typeof(AdminUsersController), nameof(AdminUsersController.GetAll)));
        Assert.False(await IsAuthorizedForActionAsync(authz, driverPrincipal, typeof(AdminUsersController), nameof(AdminUsersController.GetAll)));

        // Operator allowed vs denied operational actions.
        var operatorAllowed = new (Type, string)[]
        {
            (typeof(DriversController), nameof(DriversController.GetAll)),
            (typeof(TrucksController), nameof(TrucksController.GetAll)),
            (typeof(TrucksController), nameof(TrucksController.GetAssignedDriver)),
            (typeof(ParcelsController), nameof(ParcelsController.Create)),
            (typeof(ParcelsController), nameof(ParcelsController.Update)),
            (typeof(ConveyorVisionController), nameof(ConveyorVisionController.GetDashboard)),
            (typeof(LoadPlansController), nameof(LoadPlansController.Generate)),
            (typeof(RoutesController), nameof(RoutesController.GetAll)),
            (typeof(RoutesController), nameof(RoutesController.AssignParcel)),
            (typeof(RoutesController), nameof(RoutesController.UnassignParcel)),
            (typeof(AlertsController), nameof(AlertsController.Acknowledge)),
            (typeof(AlertsController), nameof(AlertsController.Start)),
            (typeof(AlertsController), nameof(AlertsController.Resolve)),
            (typeof(ControlTowerController), nameof(ControlTowerController.GetOverview)),
            (typeof(ReportsController), nameof(ReportsController.GetSummary)),
            (typeof(ReportsController), nameof(ReportsController.GetParcelAnalytics)),
        };

        foreach (var (ctrl, action) in operatorAllowed)
        {
            Assert.True(await IsAuthorizedForActionAsync(authz, op, ctrl, action), $"Operator should be allowed on {ctrl.Name}.{action}");
            Assert.True(await IsAuthorizedForActionAsync(authz, supervisor, ctrl, action), $"Supervisor should be allowed on {ctrl.Name}.{action}");
            Assert.True(await IsAuthorizedForActionAsync(authz, admin, ctrl, action), $"Admin should be allowed on {ctrl.Name}.{action}");
            Assert.False(await IsAuthorizedForActionAsync(authz, driverPrincipal, ctrl, action), $"Driver must be denied on {ctrl.Name}.{action}");
            Assert.False(await IsAuthorizedForActionAsync(authz, anonymous, ctrl, action), $"Anonymous must be denied on {ctrl.Name}.{action}");
        }

        var supervisorAndAdminOnly = new (Type, string)[]
        {
            (typeof(DriversController), nameof(DriversController.Create)),
            (typeof(DriversController), nameof(DriversController.Deactivate)),
            (typeof(DriversController), nameof(DriversController.Assign)),
            (typeof(TrucksController), nameof(TrucksController.Create)),
            (typeof(TrucksController), nameof(TrucksController.SetAssignedDriver)),
            (typeof(TrucksController), nameof(TrucksController.Delete)),
            (typeof(ParcelsController), nameof(ParcelsController.Delete)),
            (typeof(LoadPlansController), nameof(LoadPlansController.Confirm)),
            (typeof(LoadPlansController), nameof(LoadPlansController.Delete)),
            (typeof(RoutesController), nameof(RoutesController.Create)),
            (typeof(RoutesController), nameof(RoutesController.Delete)),
            (typeof(RoutesController), nameof(RoutesController.Reconcile)),
            (typeof(AlertsController), nameof(AlertsController.Create)),
            (typeof(AlertsController), nameof(AlertsController.Assign)),
            (typeof(AlertsController), nameof(AlertsController.Dismiss)),
            (typeof(AlertsController), nameof(AlertsController.Escalate)),
            (typeof(ControlTowerController), nameof(ControlTowerController.ExplainException)),
            (typeof(ControlTowerController), nameof(ControlTowerController.Ask)),
            (typeof(ReportsController), nameof(ReportsController.GetFleetUtilization)),
            (typeof(ReportsController), nameof(ReportsController.GetVisionAlerts)),
            (typeof(ReportsController), nameof(ReportsController.Export)),
        };

        foreach (var (ctrl, action) in supervisorAndAdminOnly)
        {
            Assert.False(await IsAuthorizedForActionAsync(authz, op, ctrl, action), $"Operator must be denied on {ctrl.Name}.{action}");
            Assert.True(await IsAuthorizedForActionAsync(authz, supervisor, ctrl, action), $"Supervisor should be allowed on {ctrl.Name}.{action}");
            Assert.True(await IsAuthorizedForActionAsync(authz, admin, ctrl, action), $"Admin should be allowed on {ctrl.Name}.{action}");
            Assert.False(await IsAuthorizedForActionAsync(authz, driverPrincipal, ctrl, action), $"Driver must be denied on {ctrl.Name}.{action}");
        }

        // Driver Portal is strictly Driver-only.
        Assert.True(await IsAuthorizedForActionAsync(authz, driverPrincipal, typeof(DriverPortalController), nameof(DriverPortalController.GetDashboard)));
        Assert.False(await IsAuthorizedForActionAsync(authz, admin, typeof(DriverPortalController), nameof(DriverPortalController.GetDashboard)));
        Assert.False(await IsAuthorizedForActionAsync(authz, supervisor, typeof(DriverPortalController), nameof(DriverPortalController.GetDashboard)));
        Assert.False(await IsAuthorizedForActionAsync(authz, op, typeof(DriverPortalController), nameof(DriverPortalController.GetDashboard)));
    }

    [Fact]
    public void AllMutatingOperationalAndAuthActions_EnforceValidateCsrf_AndSafeGetsDoNot()
    {
        var controllers = new[]
        {
            typeof(ParcelsController),
            typeof(TrucksController),
            typeof(DriversController),
            typeof(ConveyorVisionController),
            typeof(LoadPlansController),
            typeof(RoutesController),
            typeof(AlertsController),
            typeof(ControlTowerController),
            typeof(ReportsController),
            typeof(NotificationsController),
            typeof(AdminUsersController),
            typeof(DriverPortalController),
            typeof(AuthController)
        };

        foreach (var controller in controllers)
        {
            foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var isSafeGet = method.GetCustomAttributes<HttpGetAttribute>(inherit: false).Any();
                var isMutating =
                    method.GetCustomAttributes<HttpPostAttribute>(inherit: false).Any() ||
                    method.GetCustomAttributes<HttpPutAttribute>(inherit: false).Any() ||
                    method.GetCustomAttributes<HttpPatchAttribute>(inherit: false).Any() ||
                    method.GetCustomAttributes<HttpDeleteAttribute>(inherit: false).Any();

                var hasCsrf = method.GetCustomAttributes<ValidateCsrfAttribute>(inherit: false).Any();

                if (isSafeGet)
                {
                    Assert.False(hasCsrf, $"Safe GET action {controller.Name}.{method.Name} must not require CSRF.");
                }

                // Only AuthController.ValidateInvitation is a read-only POST (uses POST solely to avoid query-string tokens).
                if (isMutating && !(controller == typeof(AuthController) && method.Name == nameof(AuthController.ValidateInvitation)))
                {
                    Assert.True(hasCsrf, $"Mutating action {controller.Name}.{method.Name} must enforce [ValidateCsrf].");
                }
            }
        }
    }
}

public class DriverPortalIsolationTests
{
    private static (Truck Truck, CubeTwin.Api.Models.Route Route, RouteStop Stop, Parcel Parcel) SeedDriverRoute(
        CubeTwinDbContext db,
        Driver driver,
        string suffix)
    {
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = $"TRK-{suffix}",
            RegistrationNumber = $"REG-{suffix}",
            TruckType = "Box",
            Length = 6m,
            Width = 2.4m,
            Height = 2.4m,
            MaxWeightCapacity = 5000m,
            Status = TruckStatus.Available
        };
        var assignment = new DriverAssignment
        {
            Id = Guid.NewGuid(),
            DriverId = driver.Id,
            TruckId = truck.Id,
            IsActive = true,
            AssignedAtUtc = DateTime.UtcNow,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = $"PKG-{suffix}",
            Destination = $"Dest-{suffix}",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = 10m,
            Status = ParcelStatus.Loaded,
            TruckId = truck.TruckCode
        };
        var route = new CubeTwin.Api.Models.Route
        {
            Id = Guid.NewGuid(),
            RouteCode = $"RT-{suffix}",
            RouteName = $"Route {suffix}",
            TruckId = truck.Id,
            Status = RouteStatus.InProgress,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var stop = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            StopName = $"Stop {suffix}",
            Destination = $"Dest-{suffix}",
            SequenceNumber = 1,
            Status = RouteStopStatus.Pending
        };
        var stopParcel = new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop.Id,
            ParcelId = parcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        };

        db.Trucks.Add(truck);
        db.DriverAssignments.Add(assignment);
        db.Parcels.Add(parcel);
        db.Routes.Add(route);
        db.RouteStops.Add(stop);
        db.RouteStopParcels.Add(stopParcel);
        db.SaveChanges();

        return (truck, route, stop, parcel);
    }

    [Fact]
    public async Task DriverA_CanOnlyAccessOwnRoute_AndCannotReadOrMutateDriverBResources()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var portal = scope.ServiceProvider.GetRequiredService<IDriverPortalService>();

        var driverA = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverB = Stage2ATestHost.SeedDriver(scope, active: true);
        var userA = await Stage2ATestHost.SeedUserAsync(scope, "driver.a@example.test", AppRole.Driver, driverId: driverA.Id);
        await Stage2ATestHost.SeedUserAsync(scope, "driver.b@example.test", AppRole.Driver, driverId: driverB.Id);

        var dataA = SeedDriverRoute(db, driverA, "A1");
        var dataB = SeedDriverRoute(db, driverB, "B1");

        // Driver A dashboard contains only Driver A's truck and route.
        var dashA = await portal.GetDashboardAsync(userA.Id, driverA.Id);
        Assert.True(dashA.Succeeded);
        Assert.Equal(driverA.Id, dashA.Data!.Driver.DriverId);
        Assert.Equal(dataA.Truck.Id, dashA.Data.CurrentAssignment!.TruckId);
        Assert.Single(dashA.Data.Routes);
        Assert.Equal(dataA.Route.Id, dashA.Data.Routes[0].Id);

        // Driver A can access own route detail, update stop, and report delivery exception.
        Assert.True((await portal.GetRouteDetailAsync(userA.Id, driverA.Id, dataA.Route.Id)).Succeeded);

        var exceptionResult = await portal.ReportDeliveryExceptionAsync(
            userA.Id, driverA.Id, dataA.Route.Id, dataA.Stop.Id, dataA.Parcel.Id,
            new ReportDeliveryExceptionRequest { Reason = "Recipient unavailable" });
        Assert.True(exceptionResult.Succeeded);
        Assert.Equal(ParcelStatus.Exception, (await db.Parcels.AsNoTracking().SingleAsync(p => p.Id == dataA.Parcel.Id)).Status);

        var arrived = await portal.UpdateStopStatusAsync(
            userA.Id, driverA.Id, dataA.Route.Id, dataA.Stop.Id,
            new DriverStopStatusUpdateRequest(RouteStopStatus.Arrived));
        Assert.True(arrived.Succeeded);
        Assert.Equal(RouteStopStatus.Arrived, arrived.Data!.Status);

        // Driver A CANNOT read or mutate Driver B's route, stop, or parcel.
        var crossRead = await portal.GetRouteDetailAsync(userA.Id, driverA.Id, dataB.Route.Id);
        Assert.False(crossRead.Succeeded);
        Assert.Equal(StatusCodes.Status404NotFound, crossRead.StatusCode);

        var crossStop = await portal.UpdateStopStatusAsync(
            userA.Id, driverA.Id, dataB.Route.Id, dataB.Stop.Id,
            new DriverStopStatusUpdateRequest(RouteStopStatus.Completed));
        Assert.False(crossStop.Succeeded);
        Assert.Equal(StatusCodes.Status404NotFound, crossStop.StatusCode);
        Assert.Equal(RouteStopStatus.Pending, (await db.RouteStops.AsNoTracking().SingleAsync(s => s.Id == dataB.Stop.Id)).Status);

        var crossException = await portal.ReportDeliveryExceptionAsync(
            userA.Id, driverA.Id, dataB.Route.Id, dataB.Stop.Id, dataB.Parcel.Id,
            new ReportDeliveryExceptionRequest { Reason = "Cross-driver tamper" });
        Assert.False(crossException.Succeeded);
        Assert.Equal(StatusCodes.Status404NotFound, crossException.StatusCode);
        Assert.Equal(ParcelStatus.Loaded, (await db.Parcels.AsNoTracking().SingleAsync(p => p.Id == dataB.Parcel.Id)).Status);
    }

    [Fact]
    public async Task DriverPortal_RejectsInvalidClaims_InactiveDriver_AndDeactivatedLogin()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var portal = scope.ServiceProvider.GetRequiredService<IDriverPortalService>();

        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var user = await Stage2ATestHost.SeedUserAsync(scope, "drv@example.test", AppRole.Driver, driverId: driver.Id);

        // Missing/empty claimDriverId -> 403.
        Assert.Equal(StatusCodes.Status403Forbidden, (await portal.GetDashboardAsync(user.Id, Guid.Empty)).StatusCode);

        // Mismatched claimDriverId (trying to spoof another driver) -> 403.
        Assert.Equal(StatusCodes.Status403Forbidden, (await portal.GetDashboardAsync(user.Id, Guid.NewGuid())).StatusCode);

        // Deactivating fleet driver -> 403 immediately.
        driver.IsActive = false;
        await db.SaveChangesAsync();
        Assert.Equal(StatusCodes.Status403Forbidden, (await portal.GetDashboardAsync(user.Id, driver.Id)).StatusCode);

        // Reactivate driver, deactivate login account -> 403 immediately.
        driver.IsActive = true;
        await db.SaveChangesAsync();
        user.IsActive = false;
        await users.UpdateAsync(user);
        Assert.Equal(StatusCodes.Status403Forbidden, (await portal.GetDashboardAsync(user.Id, driver.Id)).StatusCode);
    }
}

public class PerUserNotificationReadStatusTests
{
    private static async Task<AlertNotification> SeedNotificationAsync(
        CubeTwinDbContext db,
        UserRole recipientRole,
        Guid? recipientUserId = null,
        string codeSuffix = "001")
    {
        var alert = new Alert
        {
            Id = Guid.NewGuid(),
            AlertCode = $"ALT-{codeSuffix}",
            Category = AlertCategory.Parcel,
            AlertType = AlertType.ParcelProcessingFailed,
            Severity = AlertSeverity.High,
            Status = AlertStatus.New,
            Title = $"Alert {codeSuffix}",
            Message = "Test alert",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var notification = new AlertNotification
        {
            Id = Guid.NewGuid(),
            AlertId = alert.Id,
            RecipientRole = recipientRole,
            RecipientUserId = recipientUserId,
            Title = $"Notification {codeSuffix}",
            Message = "Test notification",
            IsRead = false,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Alerts.Add(alert);
        db.AlertNotifications.Add(notification);
        await db.SaveChangesAsync();
        return notification;
    }

    private static NotificationsController BuildController(IAlertService alerts, ClaimsPrincipal principal) =>
        new(alerts)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = principal }
            }
        };

    [Fact]
    public async Task RoleWideNotification_TracksReadStatusIndependentlyPerUser_AndIsIdempotent()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var op1 = await Stage2ATestHost.SeedUserAsync(scope, "op1@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator);
        var op2 = await Stage2ATestHost.SeedUserAsync(scope, "op2@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator);

        var n1 = await SeedNotificationAsync(db, UserRole.WarehouseOperator, recipientUserId: null, "OP1");
        var n2 = await SeedNotificationAsync(db, UserRole.WarehouseOperator, recipientUserId: null, "OP2");

        var op1Ctrl = BuildController(alerts, await factory.CreateAsync(op1));
        var op2Ctrl = BuildController(alerts, await factory.CreateAsync(op2));

        // Both operators start with 2 unread notifications.
        Assert.Equal(2, (await op1Ctrl.GetUnreadCount(null, default)).Value!.UnreadCount);
        Assert.Equal(2, (await op2Ctrl.GetUnreadCount(null, default)).Value!.UnreadCount);

        // Operator 1 marks n1 read -> Operator 1 has 1 unread; Operator 2 STILL has 2 unread!
        var mark1 = await op1Ctrl.MarkRead(n1.Id, default);
        Assert.IsType<OkObjectResult>(mark1.Result);
        Assert.Equal(1, (await op1Ctrl.GetUnreadCount(null, default)).Value!.UnreadCount);
        Assert.Equal(2, (await op2Ctrl.GetUnreadCount(null, default)).Value!.UnreadCount);

        // Shared AlertNotification.IsRead column is NOT mutated.
        Assert.False((await db.AlertNotifications.AsNoTracking().SingleAsync(n => n.Id == n1.Id)).IsRead);

        // Repeated mark-one is idempotent.
        Assert.IsType<OkObjectResult>((await op1Ctrl.MarkRead(n1.Id, default)).Result);
        Assert.Equal(1, await db.AlertNotificationReads.CountAsync(r => r.AlertNotificationId == n1.Id && r.UserId == op1.Id));

        // Operator 1 marks all read -> 1 newly marked; repeated mark-all marks 0; Operator 2 still has 2 unread.
        var markAll1 = (await op1Ctrl.MarkAllRead(null, default)).Value!;
        Assert.Equal(1, markAll1.UpdatedCount);
        Assert.Equal(0, (await op1Ctrl.MarkAllRead(null, default)).Value!.UpdatedCount);
        Assert.Equal(0, (await op1Ctrl.GetUnreadCount(null, default)).Value!.UnreadCount);
        Assert.Equal(2, (await op2Ctrl.GetUnreadCount(null, default)).Value!.UnreadCount);

        // Newly invited operator sees both existing role-wide notifications as unread.
        var op3 = await Stage2ATestHost.SeedUserAsync(scope, "op3@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator);
        var op3Ctrl = BuildController(alerts, await factory.CreateAsync(op3));
        Assert.Equal(2, (await op3Ctrl.GetUnreadCount(null, default)).Value!.UnreadCount);
    }

    [Fact]
    public async Task Notifications_EnforcePrivateOwnership_AndBlockRoleFilterSpoofing()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var admin = await Stage2ATestHost.SeedUserAsync(scope, "admin@example.test", AppRole.Administrator);
        var sup = await Stage2ATestHost.SeedUserAsync(scope, "sup@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor);
        var op1 = await Stage2ATestHost.SeedUserAsync(scope, "op1@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator);
        var op2 = await Stage2ATestHost.SeedUserAsync(scope, "op2@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator);
        var drv = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverUser = await Stage2ATestHost.SeedUserAsync(scope, "drv@example.test", AppRole.Driver, driverId: drv.Id);

        var adminNotif = await SeedNotificationAsync(db, UserRole.SystemAdministrator, null, "ADM");
        var opPrivate = await SeedNotificationAsync(db, UserRole.WarehouseOperator, op1.Id, "OP-PRIV");
        var drvNotif = await SeedNotificationAsync(db, UserRole.DeliveryDriver, driverUser.Id, "DRV");

        var adminCtrl = BuildController(alerts, await factory.CreateAsync(admin));
        var supCtrl = BuildController(alerts, await factory.CreateAsync(sup));
        var op1Ctrl = BuildController(alerts, await factory.CreateAsync(op1));
        var op2Ctrl = BuildController(alerts, await factory.CreateAsync(op2));
        var drvCtrl = BuildController(alerts, await factory.CreateAsync(driverUser));

        // Operator spoofing ?role=SystemAdministrator is forced to WarehouseOperator (cannot see adminNotif).
        var opSpoof = (await op1Ctrl.GetAll(new NotificationQueryParameters { Role = UserRole.SystemAdministrator }, default)).Value!;
        Assert.DoesNotContain(opSpoof.Items, i => i.Id == adminNotif.Id);
        Assert.Contains(opSpoof.Items, i => i.Id == opPrivate.Id);

        // Operator 2 cannot see or mark Operator 1's private notification.
        var op2List = (await op2Ctrl.GetAll(new NotificationQueryParameters(), default)).Value!;
        Assert.DoesNotContain(op2List.Items, i => i.Id == opPrivate.Id);
        var op2MarkPriv = Assert.IsType<ObjectResult>((await op2Ctrl.MarkRead(opPrivate.Id, default)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, op2MarkPriv.StatusCode);

        // Driver spoofing ?role=SystemAdministrator only sees DeliveryDriver notifications.
        var drvSpoof = (await drvCtrl.GetAll(new NotificationQueryParameters { Role = UserRole.SystemAdministrator }, default)).Value!;
        Assert.Single(drvSpoof.Items);
        Assert.Equal(drvNotif.Id, drvSpoof.Items[0].Id);
        Assert.Equal(StatusCodes.Status403Forbidden,
            Assert.IsType<ObjectResult>((await drvCtrl.MarkRead(adminNotif.Id, default)).Result).StatusCode);

        // Supervisor requesting ?role=SystemAdministrator or marking adminNotif read -> 403 Forbidden.
        var supAdminReq = Assert.IsType<ObjectResult>(
            (await supCtrl.GetAll(new NotificationQueryParameters { Role = UserRole.SystemAdministrator }, default)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, supAdminReq.StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden,
            Assert.IsType<ObjectResult>((await supCtrl.MarkRead(adminNotif.Id, default)).Result).StatusCode);

        // Administrator can view and mark SystemAdministrator notifications read.
        var adminList = (await adminCtrl.GetAll(new NotificationQueryParameters { Role = UserRole.SystemAdministrator }, default)).Value!;
        Assert.Contains(adminList.Items, i => i.Id == adminNotif.Id);
        Assert.IsType<OkObjectResult>((await adminCtrl.MarkRead(adminNotif.Id, default)).Result);
    }
}

public class MigrationSnapshotConsistencyTests
{
    [Fact]
    public void DbContextModel_MatchesModelSnapshot_WithNoPendingChanges()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseNpgsql("Host=localhost;Database=unused_design_time_only")
            .Options;

        using var db = new CubeTwinDbContext(options);
        var designTimeModel = db.GetService<IDesignTimeModel>().Model;
        var snapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot!;
        var modelRuntimeInitializer = db.GetService<IModelRuntimeInitializer>();
        var snapshotModel = modelRuntimeInitializer.Initialize(snapshot.Model);

        var differ = db.GetService<IMigrationsModelDiffer>();
        var differences = differ.GetDifferences(
            snapshotModel.GetRelationalModel(),
            designTimeModel.GetRelationalModel());

        Assert.Empty(differences);
    }
}
