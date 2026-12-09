using System.Security.Claims;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CubeTwin.Api.Tests;

public class P0SecurityFixesTests
{
    private static AlertsController BuildAlertsController(IAlertService alerts, ClaimsPrincipal principal) =>
        new(alerts)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = principal }
            }
        };

    private static NotificationsController BuildNotificationsController(IAlertService alerts, ClaimsPrincipal principal) =>
        new(alerts)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = principal }
            }
        };

    [Fact]
    public async Task Operator_CannotForgeSupervisorActorIdentity_AndRealIdentityIsRecordedInAlertHistory()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var sup = await Stage2ATestHost.SeedUserAsync(scope, "sup-real@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor);
        var op = await Stage2ATestHost.SeedUserAsync(scope, "op-real@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator);

        var supCtrl = BuildAlertsController(alerts, await factory.CreateAsync(sup));
        var opCtrl = BuildAlertsController(alerts, await factory.CreateAsync(op));

        // Supervisor creates an alert while trying to spoof SystemAdministrator
        var createRes = await supCtrl.Create(new CreateAlertRequest
        {
            Category = AlertCategory.Parcel,
            AlertType = AlertType.IncompleteParcelInformation,
            Severity = AlertSeverity.Medium,
            Title = "Missing truck assignment",
            Message = "Parcel requires truck assignment.",
            ActorRole = UserRole.SystemAdministrator,
            ActorUserId = Guid.NewGuid(),
            ActorDisplayName = "Spoofed Admin"
        }, default);

        var createdObj = Assert.IsType<CreatedAtActionResult>(createRes.Result);
        var createdAlert = Assert.IsType<AlertDetailResponse>(createdObj.Value);
        Assert.Equal(UserRole.OperationsSupervisor, createdAlert.CreatedByRole);
        Assert.Equal(sup.Id, createdAlert.CreatedByUserId);

        // Operator acknowledges, starts, and resolves while trying to forge Supervisor identity
        var spoofedUserId = sup.Id;
        var ackRes = await opCtrl.Acknowledge(createdAlert.Id, new AlertActionRequest
        {
            ActorRole = UserRole.OperationsSupervisor,
            ActorUserId = spoofedUserId,
            ActorDisplayName = "Forged Supervisor"
        }, default);
        Assert.IsType<OkObjectResult>(ackRes.Result);

        var startRes = await opCtrl.Start(createdAlert.Id, new AlertActionRequest
        {
            ActorRole = UserRole.SystemAdministrator,
            ActorUserId = spoofedUserId,
            ActorDisplayName = "Forged Admin"
        }, default);
        Assert.IsType<OkObjectResult>(startRes.Result);

        var resolveRes = await opCtrl.Resolve(createdAlert.Id, new ResolveAlertRequest
        {
            ResolutionNotes = "Assigned parcel to truck.",
            ActorRole = UserRole.OperationsSupervisor,
            ActorUserId = spoofedUserId,
            ActorDisplayName = "Forged Supervisor"
        }, default);
        var resolvedAlert = Assert.IsType<AlertDetailResponse>(Assert.IsType<OkObjectResult>(resolveRes.Result).Value);

        Assert.Equal(UserRole.WarehouseOperator, resolvedAlert.AcknowledgedByRole);
        Assert.Equal(op.Id, resolvedAlert.AcknowledgedByUserId);
        Assert.Equal(UserRole.WarehouseOperator, resolvedAlert.ResolvedByRole);
        Assert.Equal(op.Id, resolvedAlert.ResolvedByUserId);

        var history = Assert.IsType<List<AlertActivityHistoryResponse>>(
            Assert.IsType<OkObjectResult>((await opCtrl.GetHistory(createdAlert.Id, default)).Result).Value);

        var createdEntry = Assert.Single(history, h => h.Action == AlertAction.Created);
        Assert.Equal(UserRole.OperationsSupervisor, createdEntry.ActorRole);
        Assert.Equal(sup.Id, createdEntry.ActorUserId);
        Assert.Equal("sup-real@example.test", createdEntry.ActorDisplayName);

        foreach (var action in new[] { AlertAction.Acknowledged, AlertAction.Started, AlertAction.Resolved })
        {
            var entry = Assert.Single(history, h => h.Action == action);
            Assert.Equal(UserRole.WarehouseOperator, entry.ActorRole);
            Assert.Equal(op.Id, entry.ActorUserId);
            Assert.Equal("op-real@example.test", entry.ActorDisplayName);
        }
    }

    [Fact]
    public async Task UnauthenticatedOrInvalidIdentity_CannotCreateAlertActivity()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();

        var anonCtrl = BuildAlertsController(alerts, new ClaimsPrincipal(new ClaimsIdentity()));
        var anonRes = await anonCtrl.Create(new CreateAlertRequest
        {
            Category = AlertCategory.System,
            AlertType = AlertType.ParcelProcessingFailed,
            Severity = AlertSeverity.High,
            Title = "Anon attempt",
            Message = "Should fail."
        }, default);

        var statusRes = Assert.IsType<ObjectResult>(anonRes.Result);
        Assert.Equal(StatusCodes.Status401Unauthorized, statusRes.StatusCode);
        Assert.Equal(0, await db.Alerts.CountAsync());
        Assert.Equal(0, await db.AlertActivityHistory.CountAsync());
    }

    [Fact]
    public async Task DriverA_CannotViewOrMarkRead_DriverB_OrBroadcastDriverNotifications()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var driverA = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverB = Stage2ATestHost.SeedDriver(scope, active: true);
        var userA = await Stage2ATestHost.SeedUserAsync(scope, "driver-a@example.test", AppRole.Driver, driverId: driverA.Id);
        var userB = await Stage2ATestHost.SeedUserAsync(scope, "driver-b@example.test", AppRole.Driver, driverId: driverB.Id);

        var now = DateTimeOffset.UtcNow;
        var alert = new Alert
        {
            Id = Guid.NewGuid(),
            AlertCode = "ALT-DRV-ISO-1",
            Category = AlertCategory.Route,
            AlertType = AlertType.ParcelDeliveryException,
            Severity = AlertSeverity.High,
            Status = AlertStatus.Assigned,
            Title = "Driver B Delivery Issue",
            Message = "Stop issue on Driver B route.",
            CreatedAt = now,
            UpdatedAt = now
        };
        var notifForB = new AlertNotification
        {
            Id = Guid.NewGuid(),
            AlertId = alert.Id,
            RecipientRole = UserRole.DeliveryDriver,
            RecipientUserId = userB.Id,
            Title = "Assigned to Driver B",
            Message = "Private to Driver B",
            IsRead = false,
            CreatedAt = now
        };
        var legacyBroadcastDriverNotif = new AlertNotification
        {
            Id = Guid.NewGuid(),
            AlertId = alert.Id,
            RecipientRole = UserRole.DeliveryDriver,
            RecipientUserId = null,
            Title = "Legacy Untargeted Driver Broadcast",
            Message = "Must not leak to any driver",
            IsRead = false,
            CreatedAt = now
        };
        db.Alerts.Add(alert);
        db.AlertNotifications.AddRange(notifForB, legacyBroadcastDriverNotif);
        await db.SaveChangesAsync();

        var ctrlA = BuildNotificationsController(alerts, await factory.CreateAsync(userA));
        var ctrlB = BuildNotificationsController(alerts, await factory.CreateAsync(userB));

        // Driver A sees neither Driver B's notification nor the untargeted broadcast
        var listA = (await ctrlA.GetAll(new NotificationQueryParameters(), default)).Value!;
        Assert.Empty(listA.Items);
        Assert.Equal(0, (await ctrlA.GetUnreadCount(null, default)).Value!.UnreadCount);

        // Driver A cannot mark Driver B's notification or the untargeted broadcast as read
        var markBRes = Assert.IsType<ObjectResult>((await ctrlA.MarkRead(notifForB.Id, default)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, markBRes.StatusCode);

        var markBroadcastRes = Assert.IsType<ObjectResult>((await ctrlA.MarkRead(legacyBroadcastDriverNotif.Id, default)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, markBroadcastRes.StatusCode);

        // Driver B sees ONLY their own targeted notification (not the untargeted broadcast)
        var listB = (await ctrlB.GetAll(new NotificationQueryParameters(), default)).Value!;
        Assert.Single(listB.Items);
        Assert.Equal(notifForB.Id, listB.Items[0].Id);
        Assert.Equal(1, (await ctrlB.GetUnreadCount(null, default)).Value!.UnreadCount);
    }

    [Fact]
    public async Task AssignedDriverNotification_ResolvesIntendedDriverFromTruckAssignment_AndIsIsolatedToThatDriver()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var sup = await Stage2ATestHost.SeedUserAsync(scope, "sup-assign@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor);
        var driverA = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverB = Stage2ATestHost.SeedDriver(scope, active: true);
        var userA = await Stage2ATestHost.SeedUserAsync(scope, "drv-target-a@example.test", AppRole.Driver, driverId: driverA.Id);
        var userB = await Stage2ATestHost.SeedUserAsync(scope, "drv-target-b@example.test", AppRole.Driver, driverId: driverB.Id);

        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-ISO-01",
            RegistrationNumber = "TN-01-ISO-0001",
            TruckType = "Box Truck",
            Length = 6m,
            Width = 2.4m,
            Height = 2.4m,
            MaxWeightCapacity = 3000m,
            Status = TruckStatus.Available
        };
        db.Trucks.Add(truck);
        db.DriverAssignments.Add(new DriverAssignment
        {
            Id = Guid.NewGuid(),
            DriverId = driverA.Id,
            TruckId = truck.Id,
            IsActive = true,
            AssignedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var supCtrl = BuildAlertsController(alerts, await factory.CreateAsync(sup));
        var createRes = await supCtrl.Create(new CreateAlertRequest
        {
            Category = AlertCategory.Truck,
            AlertType = AlertType.TruckWeightCapacityNearLimit,
            Severity = AlertSeverity.High,
            Title = "Truck capacity warning",
            Message = "Inspect load distribution on TRK-ISO-01.",
            TruckId = truck.Id
        }, default);
        var createdAlert = Assert.IsType<AlertDetailResponse>(Assert.IsType<CreatedAtActionResult>(createRes.Result).Value);

        // Assign alert to DeliveryDriver WITHOUT specifying AssignedToUserId:
        // backend resolves Driver A's ApplicationUser.Id from the truck's active DriverAssignment.
        var assignRes = await supCtrl.Assign(createdAlert.Id, new AssignAlertRequest
        {
            AssignedToRole = UserRole.DeliveryDriver,
            Notes = "Please verify cargo securement."
        }, default);
        var assignedAlert = Assert.IsType<AlertDetailResponse>(Assert.IsType<OkObjectResult>(assignRes.Result).Value);
        Assert.Equal(userA.Id, assignedAlert.AssignedToUserId);

        var ctrlA = BuildNotificationsController(alerts, await factory.CreateAsync(userA));
        var ctrlB = BuildNotificationsController(alerts, await factory.CreateAsync(userB));

        // Driver A sees the assigned notification and can mark it read
        var listA = (await ctrlA.GetAll(new NotificationQueryParameters(), default)).Value!;
        var notifA = Assert.Single(listA.Items);
        Assert.Equal(userA.Id, notifA.RecipientUserId);
        Assert.False(notifA.IsRead);

        var markOk = Assert.IsType<OkObjectResult>((await ctrlA.MarkRead(notifA.Id, default)).Result);
        Assert.True(Assert.IsType<AlertNotificationResponse>(markOk.Value).IsRead);
        Assert.Equal(0, (await ctrlA.GetUnreadCount(null, default)).Value!.UnreadCount);

        // Driver B sees 0 notifications
        var listB = (await ctrlB.GetAll(new NotificationQueryParameters(), default)).Value!;
        Assert.Empty(listB.Items);
    }

    [Fact]
    public async Task AdminSupervisorAndOperator_NotificationBehaviorRemainsIntact()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var admin = await Stage2ATestHost.SeedUserAsync(scope, "adm-notif@example.test", AppRole.Administrator);
        var sup = await Stage2ATestHost.SeedUserAsync(scope, "sup-notif@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor);
        var op = await Stage2ATestHost.SeedUserAsync(scope, "op-notif@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator);

        var supCtrl = BuildAlertsController(alerts, await factory.CreateAsync(sup));
        await supCtrl.Create(new CreateAlertRequest
        {
            Category = AlertCategory.System,
            AlertType = AlertType.ParcelProcessingFailed,
            Severity = AlertSeverity.High,
            Title = "Technical failure",
            Message = "Warehouse + Admin recipients.",
            IsTechnicalFailure = true
        }, default);

        var adminNotifs = BuildNotificationsController(alerts, await factory.CreateAsync(admin));
        var supNotifs = BuildNotificationsController(alerts, await factory.CreateAsync(sup));
        var opNotifs = BuildNotificationsController(alerts, await factory.CreateAsync(op));

        // Admin sees both WarehouseOperator and SystemAdministrator role notifications
        var adminAll = (await adminNotifs.GetAll(new NotificationQueryParameters(), default)).Value!;
        Assert.Equal(2, adminAll.TotalCount);

        // Supervisor sees WarehouseOperator notification, blocked from SystemAdministrator
        var supAll = (await supNotifs.GetAll(new NotificationQueryParameters(), default)).Value!;
        Assert.Single(supAll.Items);
        Assert.Equal(UserRole.WarehouseOperator, supAll.Items[0].RecipientRole);

        // Operator sees WarehouseOperator notification and can mark it read independently of Supervisor
        var opAll = (await opNotifs.GetAll(new NotificationQueryParameters(), default)).Value!;
        var opItem = Assert.Single(opAll.Items);
        Assert.IsType<OkObjectResult>((await opNotifs.MarkRead(opItem.Id, default)).Result);
        Assert.Equal(0, (await opNotifs.GetUnreadCount(null, default)).Value!.UnreadCount);
        Assert.Equal(1, (await supNotifs.GetUnreadCount(null, default)).Value!.UnreadCount);
    }
}
