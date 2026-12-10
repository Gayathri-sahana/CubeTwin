using System.Security.Claims;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CubeTwin.Api.Tests;

public class Stage1P0WorkflowCorrectionsTests
{
    private sealed class RecordingControlTowerNotifier : IControlTowerNotificationService
    {
        public List<ControlTowerUpdateEvent> Events { get; } = [];

        public Task PublishAsync(ControlTowerUpdateEvent update, CancellationToken cancellationToken = default)
        {
            Events.Add(update);
            return Task.CompletedTask;
        }
    }

    private sealed class FailingCreateAlertService : IAlertService
    {
        public Task<AlertServiceResult<AlertDetailResponse>> CreateAlertAsync(CreateAlertRequest request, CancellationToken ct = default) =>
            Task.FromResult(AlertServiceResult<AlertDetailResponse>.Conflict("Simulated alert failure", "Alert creation failed."));

        public Task<PagedResponse<AlertSummaryItemResponse>> GetAlertsAsync(AlertQueryParameters query, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<AlertDetailResponse>> GetAlertByIdAsync(Guid id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertSummaryResponse> GetSummaryAsync(UserRole? role = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<AlertDetailResponse>> RaiseParcelProcessingFailedAsync(Guid? parcelId, string? trackingNumber, string reason, bool isTechnicalFailure, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<AlertDetailResponse>> RaiseParcelDimensionDetectionFailedAsync(Guid? parcelId, string? trackingNumber, string reason, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<AlertDetailResponse>> RaiseParcelDimensionVerificationRequiredAsync(Guid parcelId, string trackingNumber, string reason, CancellationToken ct = default) => throw new NotImplementedException();
        public Task ResolveActiveAlertByDedupeKeyAsync(string dedupeKey, string resolutionNotes, CancellationToken ct = default) => Task.CompletedTask;
        public Task SyncTruckCapacityAlertAsync(string truckCode, CancellationToken ct = default) => Task.CompletedTask;
        public Task<AlertServiceResult<AlertDetailResponse>> AcknowledgeAsync(Guid id, AlertActionRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<AlertDetailResponse>> AssignAsync(Guid id, AssignAlertRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<AlertDetailResponse>> ReassignAsync(Guid id, AssignAlertRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<AlertDetailResponse>> StartAsync(Guid id, AlertActionRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<AlertDetailResponse>> ResolveAsync(Guid id, ResolveAlertRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<AlertDetailResponse>> DismissAsync(Guid id, DismissAlertRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<AlertDetailResponse>> EscalateAsync(Guid id, EscalateAlertRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<List<AlertActivityHistoryResponse>>> GetHistoryAsync(Guid alertId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<PagedResponse<AlertNotificationResponse>> GetNotificationsAsync(NotificationQueryParameters query, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<UnreadCountResponse> GetUnreadCountAsync(UserRole? role = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<AlertNotificationResponse>> MarkNotificationReadAsync(Guid id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<MarkAllReadResponse> MarkAllNotificationsReadAsync(UserRole? role = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<PagedResponse<AlertNotificationResponse>> GetNotificationsForUserAsync(NotificationAccessScope scope, NotificationQueryParameters query, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<UnreadCountResponse> GetUnreadCountForUserAsync(NotificationAccessScope scope, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AlertServiceResult<AlertNotificationResponse>> MarkNotificationReadForUserAsync(Guid id, NotificationAccessScope scope, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<MarkAllReadResponse> MarkAllNotificationsReadForUserAsync(NotificationAccessScope scope, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class StubImageStorage : IImageStorageService
    {
        public Task<string> SaveImageAsync(Stream content, string originalFileName, CancellationToken cancellationToken = default) => Task.FromResult("stub.jpg");
        public Task<Stream?> OpenReadAsync(string imageReference, CancellationToken cancellationToken = default) => Task.FromResult<Stream?>(null);
        public bool Exists(string imageReference) => false;
        public Task DeleteAsync(string imageReference, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public string GetContentType(string imageReference) => "image/jpeg";
    }

    private sealed class StubDetectionService : IParcelDetectionService
    {
        public DetectionResultDto AnalyzeImage(byte[] imageBytes, ProcessParcelImageRequest? request = null) => throw new NotImplementedException();
    }

    private static (Truck Truck, Models.Route Route, RouteStop Stop1, RouteStop Stop2, Parcel Parcel1) SeedTruckRouteAndStops(
        CubeTwinDbContext db,
        RouteStatus routeStatus = RouteStatus.InProgress,
        decimal truckMaxWeight = 100m,
        decimal parcelWeight = 95m,
        bool assignParcelToStop1 = true)
    {
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = $"TRK-S1-{Guid.NewGuid():N}"[..14].ToUpperInvariant(),
            RegistrationNumber = $"TN-01-{Random.Shared.Next(1000, 9999)}",
            TruckType = "Box Truck",
            Length = 6m,
            Width = 2.4m,
            Height = 2.4m,
            MaxWeightCapacity = truckMaxWeight,
            Status = TruckStatus.Available
        };

        var route = new Models.Route
        {
            Id = Guid.NewGuid(),
            RouteCode = $"RT-S1-{Random.Shared.Next(100, 999)}",
            RouteName = "Stage 1 Route",
            TruckId = truck.Id,
            Status = routeStatus,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var stop1 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            StopName = "Stop Alpha",
            Destination = "Chennai Central",
            SequenceNumber = 1,
            Status = RouteStopStatus.Pending
        };

        var stop2 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            StopName = "Stop Beta",
            Destination = "Coimbatore Hub",
            SequenceNumber = 2,
            Status = RouteStopStatus.Pending
        };

        var parcel1 = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = $"CT-S1-{Guid.NewGuid():N}"[..16].ToUpperInvariant(),
            Destination = "Chennai Central",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = parcelWeight,
            DeliverySequence = 1,
            Status = ParcelStatus.Loading,
            TruckId = truck.TruckCode
        };

        db.Trucks.Add(truck);
        db.Routes.Add(route);
        db.RouteStops.AddRange(stop1, stop2);
        db.Parcels.Add(parcel1);

        if (assignParcelToStop1)
        {
            db.RouteStopParcels.Add(new RouteStopParcel
            {
                Id = Guid.NewGuid(),
                RouteStopId = stop1.Id,
                ParcelId = parcel1.Id,
                AssignedAt = DateTimeOffset.UtcNow
            });
        }

        db.SaveChanges();
        return (truck, route, stop1, stop2, parcel1);
    }

    // ---- B1: DriverPortalService parity with RoutesController ----

    [Fact]
    public async Task DriverPortal_BlocksOutOfOrderStopCompletion_AndSkippingStopWithParcels()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var notifier = new RecordingControlTowerNotifier();
        var portal = new DriverPortalService(db, rules, alerts, notifier);

        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverUser = await Stage2ATestHost.SeedUserAsync(scope, "drv-b1-a@example.test", AppRole.Driver, driverId: driver.Id);
        var (truck, route, stop1, stop2, _) = SeedTruckRouteAndStops(db);

        db.DriverAssignments.Add(new DriverAssignment
        {
            Id = Guid.NewGuid(),
            DriverId = driver.Id,
            TruckId = truck.Id,
            IsActive = true,
            AssignedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        // 1. Out-of-order stop completion (Stop 2 while Stop 1 is Pending) -> 409 Conflict
        var outOfOrder = await portal.UpdateStopStatusAsync(
            driverUser.Id, driver.Id, route.Id, stop2.Id,
            new DriverStopStatusUpdateRequest(RouteStopStatus.Completed));
        Assert.False(outOfOrder.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, outOfOrder.StatusCode);
        Assert.Equal("Out-of-order stop completion", outOfOrder.ErrorTitle);

        // 2. Skipping Stop 1 while it still has assigned parcels -> 409 Conflict
        var skipWithParcels = await portal.UpdateStopStatusAsync(
            driverUser.Id, driver.Id, route.Id, stop1.Id,
            new DriverStopStatusUpdateRequest(RouteStopStatus.Skipped));
        Assert.False(skipWithParcels.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, skipWithParcels.StatusCode);
        Assert.Equal("Stop has assigned parcels", skipWithParcels.ErrorTitle);
    }

    [Fact]
    public async Task DriverPortal_AllSkippedRouteIsNotCompleted_AndRaisesRouteStopSkippedAlert()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var notifier = new RecordingControlTowerNotifier();
        var portal = new DriverPortalService(db, rules, alerts, notifier);

        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverUser = await Stage2ATestHost.SeedUserAsync(scope, "drv-b1-skip@example.test", AppRole.Driver, driverId: driver.Id);
        var (truck, route, stop1, stop2, _) = SeedTruckRouteAndStops(db, assignParcelToStop1: false);

        db.DriverAssignments.Add(new DriverAssignment
        {
            Id = Guid.NewGuid(),
            DriverId = driver.Id,
            TruckId = truck.Id,
            IsActive = true,
            AssignedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        // Skip both empty stops on an InProgress route
        var skip1 = await portal.UpdateStopStatusAsync(
            driverUser.Id, driver.Id, route.Id, stop1.Id,
            new DriverStopStatusUpdateRequest(RouteStopStatus.Skipped));
        Assert.True(skip1.Succeeded);

        var skip2 = await portal.UpdateStopStatusAsync(
            driverUser.Id, driver.Id, route.Id, stop2.Id,
            new DriverStopStatusUpdateRequest(RouteStopStatus.Skipped));
        Assert.True(skip2.Succeeded);

        // Route must NOT be marked Completed when 0 stops were completed
        var updatedRoute = await db.Routes.AsNoTracking().SingleAsync(r => r.Id == route.Id);
        Assert.Equal(RouteStatus.InProgress, updatedRoute.Status);

        // RouteStopSkipped alerts must be raised with driver actor attribution
        var skipAlerts = await db.Alerts.AsNoTracking()
            .Where(a => a.AlertType == AlertType.RouteStopSkipped && a.RouteId == route.Id)
            .ToListAsync();
        Assert.Equal(2, skipAlerts.Count);
        Assert.All(skipAlerts, a =>
        {
            Assert.Equal(UserRole.DeliveryDriver, a.CreatedByRole);
            Assert.Equal(driverUser.Id, a.CreatedByUserId);
        });
        Assert.Contains(notifier.Events, e => e.EventType == "RouteStopUpdated");
    }

    [Fact]
    public async Task DriverPortal_StopCompletion_SyncsCapacityAlert_ExcludesDeliveredWeight_AndPublishesSignalR()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var notifier = new RecordingControlTowerNotifier();
        var portal = new DriverPortalService(db, rules, alerts, notifier);

        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverUser = await Stage2ATestHost.SeedUserAsync(scope, "drv-b1-done@example.test", AppRole.Driver, driverId: driver.Id);
        var (truck, route, stop1, _, _) = SeedTruckRouteAndStops(db, truckMaxWeight: 100m, parcelWeight: 95m);

        db.DriverAssignments.Add(new DriverAssignment
        {
            Id = Guid.NewGuid(),
            DriverId = driver.Id,
            TruckId = truck.Id,
            IsActive = true,
            AssignedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        // Trigger capacity near-limit alert (95%)
        await alerts.SyncTruckCapacityAlertAsync(truck.TruckCode);
        Assert.True(await db.Alerts.AnyAsync(a =>
            a.AlertType == AlertType.TruckWeightCapacityNearLimit &&
            a.TruckId == truck.Id &&
            a.Status == AlertStatus.New));

        // Driver completes Stop 1 -> parcel becomes Delivered -> capacity drops to 0% -> alert resolves
        var completeRes = await portal.UpdateStopStatusAsync(
            driverUser.Id, driver.Id, route.Id, stop1.Id,
            new DriverStopStatusUpdateRequest(RouteStopStatus.Completed));
        Assert.True(completeRes.Succeeded);
        Assert.Equal(0m, completeRes.Data!.AssignedWeight);

        var capAlert = await db.Alerts.AsNoTracking()
            .SingleAsync(a => a.AlertType == AlertType.TruckWeightCapacityNearLimit && a.TruckId == truck.Id);
        Assert.Equal(AlertStatus.Resolved, capAlert.Status);

        // Dashboard and RouteDetail also exclude Delivered parcels from AssignedWeight
        var dashboard = await portal.GetDashboardAsync(driverUser.Id, driver.Id);
        Assert.True(dashboard.Succeeded);
        Assert.Equal(0m, dashboard.Data!.Routes.Single().AssignedWeight);

        var routeDetail = await portal.GetRouteDetailAsync(driverUser.Id, driver.Id, route.Id);
        Assert.True(routeDetail.Succeeded);
        Assert.Equal(0m, routeDetail.Data!.AssignedWeight);
        Assert.Equal(0m, routeDetail.Data.Stops.First(s => s.Id == stop1.Id).AssignedWeight);

        Assert.Contains(notifier.Events, e => e.EventType == "RouteStopCompleted" && e.EntityId == route.Id);
    }

    // ---- B3: ParcelsController.Update confirmed loading-plan lock ----

    [Fact]
    public async Task ParcelsController_Update_BlocksChangingOrClearingTruck_WhenLockedInConfirmedNonRouteLoadPlan()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

        var truck1 = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-LOCK-1",
            RegistrationNumber = "TN-10-1001",
            TruckType = "Box Truck",
            Length = 6m,
            Width = 2.4m,
            Height = 2.4m,
            MaxWeightCapacity = 1000m,
            Status = TruckStatus.Available
        };
        var truck2 = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-LOCK-2",
            RegistrationNumber = "TN-10-1002",
            TruckType = "Box Truck",
            Length = 6m,
            Width = 2.4m,
            Height = 2.4m,
            MaxWeightCapacity = 1000m,
            Status = TruckStatus.Available
        };
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CT-LOCK-001",
            Destination = "Madurai",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = 10m,
            DeliverySequence = 1,
            Status = ParcelStatus.Loading,
            TruckId = truck1.TruckCode
        };
        var plan = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-CONF-001",
            TruckId = truck1.Id,
            RouteId = null, // non-route loading plan
            Status = LoadingPlanStatus.Confirmed,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        var planItem = new LoadingPlanItem
        {
            Id = Guid.NewGuid(),
            LoadingPlanId = plan.Id,
            ParcelId = parcel.Id,
            IsPlaced = true
        };
        db.Trucks.AddRange(truck1, truck2);
        db.Parcels.Add(parcel);
        db.LoadingPlans.Add(plan);
        db.LoadingPlanItems.Add(planItem);
        await db.SaveChangesAsync();

        var controller = new ParcelsController(db);

        // Attempt to change TruckId to truck2 -> 409 Conflict
        var reassignRes = await controller.Update(parcel.Id, new UpdateParcelRequest
        {
            TrackingNumber = parcel.TrackingNumber,
            Destination = parcel.Destination,
            LengthM = parcel.Length,
            WidthM = parcel.Width,
            HeightM = parcel.Height,
            WeightKg = parcel.Weight,
            DeliverySequence = parcel.DeliverySequence,
            Status = parcel.Status,
            TruckId = truck2.TruckCode
        });
        var reassignConflict = Assert.IsType<ConflictObjectResult>(reassignRes.Result);
        Assert.Equal("Parcel is locked in a confirmed loading plan", Assert.IsType<ProblemDetails>(reassignConflict.Value).Title);

        // Attempt to clear TruckId to null -> 409 Conflict
        var clearRes = await controller.Update(parcel.Id, new UpdateParcelRequest
        {
            TrackingNumber = parcel.TrackingNumber,
            Destination = parcel.Destination,
            LengthM = parcel.Length,
            WidthM = parcel.Width,
            HeightM = parcel.Height,
            WeightKg = parcel.Weight,
            DeliverySequence = parcel.DeliverySequence,
            Status = parcel.Status,
            TruckId = null
        });
        var clearConflict = Assert.IsType<ConflictObjectResult>(clearRes.Result);
        Assert.Equal("Parcel is locked in a confirmed loading plan", Assert.IsType<ProblemDetails>(clearConflict.Value).Title);
    }

    // ---- B4: RoutesController route-parcel sync, capacity sync & incomplete alert resolution ----

    [Fact]
    public async Task RoutesController_AssignUpdateUnassignAndReconcile_SyncDestinationSequenceAndAlerts()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var controller = new RoutesController(db, alerts);

        var (truck, route, stop1, stop2, existingParcel) = SeedTruckRouteAndStops(
            db, routeStatus: RouteStatus.Planned, truckMaxWeight: 100m, parcelWeight: 50m, assignParcelToStop1: false);

        // Make existingParcel unassigned and in Loading status with an active IncompleteParcelInformation alert
        existingParcel.TruckId = null;
        existingParcel.Destination = "Hub Intake";
        existingParcel.DeliverySequence = 99;
        existingParcel.Weight = 95m;
        await db.SaveChangesAsync();

        await alerts.CreateAlertAsync(new CreateAlertRequest
        {
            Category = AlertCategory.Parcel,
            AlertType = AlertType.IncompleteParcelInformation,
            Severity = AlertSeverity.Medium,
            Title = "Incomplete parcel",
            Message = "Missing truck assignment.",
            DedupeKey = $"IncompleteParcelInformation:{existingParcel.Id:D}",
            ParcelId = existingParcel.Id
        });

        // 1. AssignParcel syncs Destination, DeliverySequence, resolves IncompleteParcelInformation, and raises TruckWeightCapacityNearLimit
        var assignRes = await controller.AssignParcel(route.Id, stop2.Id, existingParcel.Id);
        Assert.IsType<CreatedResult>(assignRes.Result);

        var refreshedParcel = await db.Parcels.AsNoTracking().SingleAsync(p => p.Id == existingParcel.Id);
        Assert.Equal(truck.TruckCode, refreshedParcel.TruckId);
        Assert.Equal(stop2.Destination, refreshedParcel.Destination);
        Assert.Equal(stop2.SequenceNumber, refreshedParcel.DeliverySequence);

        var incompleteAlert = await db.Alerts.AsNoTracking()
            .SingleAsync(a => a.AlertType == AlertType.IncompleteParcelInformation && a.ParcelId == existingParcel.Id);
        Assert.Equal(AlertStatus.Resolved, incompleteAlert.Status);

        var capAlert = await db.Alerts.AsNoTracking()
            .SingleAsync(a => a.AlertType == AlertType.TruckWeightCapacityNearLimit && a.TruckId == truck.Id);
        Assert.Equal(AlertStatus.New, capAlert.Status);

        // 2. UpdateStop propagates edited Destination and SequenceNumber to assigned non-Delivered parcel
        var updateStopRes = await controller.UpdateStop(route.Id, stop2.Id, new UpdateRouteStopRequest
        {
            StopName = "Stop Beta Updated",
            Destination = "Salem Distribution Hub",
            SequenceNumber = 3,
            Status = RouteStopStatus.Pending
        });
        Assert.NotNull(updateStopRes.Value);

        refreshedParcel = await db.Parcels.AsNoTracking().SingleAsync(p => p.Id == existingParcel.Id);
        Assert.Equal("Salem Distribution Hub", refreshedParcel.Destination);
        Assert.Equal(3, refreshedParcel.DeliverySequence);

        // 3. UnassignParcel (when Received -> clears TruckId) resolves TruckWeightCapacityNearLimit
        var trackedParcel = await db.Parcels.SingleAsync(p => p.Id == existingParcel.Id);
        trackedParcel.Status = ParcelStatus.Received;
        await db.SaveChangesAsync();

        var unassignRes = await controller.UnassignParcel(route.Id, stop2.Id, existingParcel.Id);
        Assert.IsType<NoContentResult>(unassignRes);

        capAlert = await db.Alerts.AsNoTracking()
            .SingleAsync(a => a.AlertType == AlertType.TruckWeightCapacityNearLimit && a.TruckId == truck.Id);
        Assert.Equal(AlertStatus.Resolved, capAlert.Status);

        // 4. Reconcile syncs truck capacity alert when transitioning a completed stop's parcel to Delivered
        var trackedP = await db.Parcels.SingleAsync(p => p.Id == existingParcel.Id);
        trackedP.TruckId = truck.TruckCode;
        trackedP.Status = ParcelStatus.Loading;
        db.RouteStopParcels.Add(new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop1.Id,
            ParcelId = existingParcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        });
        var trackedStop1 = await db.RouteStops.SingleAsync(s => s.Id == stop1.Id);
        trackedStop1.Status = RouteStopStatus.Completed;
        await db.SaveChangesAsync();

        await alerts.SyncTruckCapacityAlertAsync(truck.TruckCode);
        Assert.True(await db.Alerts.AnyAsync(a =>
            a.AlertType == AlertType.TruckWeightCapacityNearLimit &&
            a.TruckId == truck.Id &&
            a.Status == AlertStatus.New));

        await controller.Reconcile();
        var activeCapAfterReconcile = await db.Alerts.AsNoTracking()
            .AnyAsync(a => a.AlertType == AlertType.TruckWeightCapacityNearLimit &&
                           a.TruckId == truck.Id &&
                           a.Status != AlertStatus.Resolved &&
                           a.Status != AlertStatus.Dismissed);
        Assert.False(activeCapAfterReconcile);
    }

    // ---- B9: Delivery exception actor attribution ----

    [Fact]
    public async Task DeliveryException_RecordsAuthenticatedSupervisorInRoutesController_AndDriverUserIdInDriverPortal()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var sup = await Stage2ATestHost.SeedUserAsync(scope, "sup-b9@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor);
        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverUser = await Stage2ATestHost.SeedUserAsync(scope, "drv-b9@example.test", AppRole.Driver, driverId: driver.Id);

        var (truck, route, stop1, _, parcel1) = SeedTruckRouteAndStops(db);
        db.DriverAssignments.Add(new DriverAssignment
        {
            Id = Guid.NewGuid(),
            DriverId = driver.Id,
            TruckId = truck.Id,
            IsActive = true,
            AssignedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        // 1. Authenticated Supervisor via RoutesController -> recorded as OperationsSupervisor with Supervisor's UserId
        var routesCtrl = new RoutesController(db, alerts)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = await factory.CreateAsync(sup) }
            }
        };

        var supExRes = await routesCtrl.ReportDeliveryException(
            route.Id, stop1.Id, parcel1.Id,
            new ReportDeliveryExceptionRequest { Reason = "Recipient unavailable", ActorDisplayName = "Spoofed Name" });
        var supAlert = Assert.IsType<AlertDetailResponse>(Assert.IsType<CreatedResult>(supExRes.Result).Value);
        Assert.Equal(UserRole.OperationsSupervisor, supAlert.CreatedByRole);
        Assert.Equal(sup.Id, supAlert.CreatedByUserId);

        // 2. Authenticated Driver via DriverPortalService -> recorded as DeliveryDriver with driverUser.Id + SignalR event
        var parcel2 = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CT-B9-DRV-2",
            Destination = stop1.Destination,
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 5m,
            DeliverySequence = 1,
            Status = ParcelStatus.Loading,
            TruckId = truck.TruckCode
        };
        db.Parcels.Add(parcel2);
        db.RouteStopParcels.Add(new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop1.Id,
            ParcelId = parcel2.Id,
            AssignedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var notifier = new RecordingControlTowerNotifier();
        var portal = new DriverPortalService(db, rules, alerts, notifier);
        var drvExRes = await portal.ReportDeliveryExceptionAsync(
            driverUser.Id, driver.Id, route.Id, stop1.Id, parcel2.Id,
            new ReportDeliveryExceptionRequest { Reason = "Gate locked" });

        Assert.True(drvExRes.Succeeded);
        Assert.Equal(UserRole.DeliveryDriver, drvExRes.Data!.CreatedByRole);
        Assert.Equal(driverUser.Id, drvExRes.Data.CreatedByUserId);
        Assert.Contains(notifier.Events, e => e.EventType == "ParcelDeliveryException" && e.EntityId == parcel2.Id);
    }

    // ---- Stage 1 Hardening Regression Tests ----

    [Fact]
    public async Task FailedAlertCreation_BlocksCommitAndPublishesNoSignalR_InDriverPortalAndRoutesController()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();

        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverUser = await Stage2ATestHost.SeedUserAsync(scope, "drv-fail-alert@example.test", AppRole.Driver, driverId: driver.Id);
        var (truck, route, stop1, stop2, parcel1) = SeedTruckRouteAndStops(db, routeStatus: RouteStatus.InProgress);

        db.DriverAssignments.Add(new DriverAssignment
        {
            Id = Guid.NewGuid(),
            DriverId = driver.Id,
            TruckId = truck.Id,
            IsActive = true,
            AssignedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var failingAlerts = new FailingCreateAlertService();
        var notifier = new RecordingControlTowerNotifier();
        var portal = new DriverPortalService(db, rules, failingAlerts, notifier);

        // 1. DriverPortal ReportDeliveryException fails when alert creation returns Succeeded == false -> no SignalR
        var exRes = await portal.ReportDeliveryExceptionAsync(
            driverUser.Id, driver.Id, route.Id, stop1.Id, parcel1.Id,
            new ReportDeliveryExceptionRequest { Reason = "Damaged package" });
        Assert.False(exRes.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, exRes.StatusCode);
        Assert.Empty(notifier.Events);

        // 2. DriverPortal UpdateStopStatus(Skipped) on InProgress route fails when RouteStopSkipped alert fails -> no SignalR
        var skipRes = await portal.UpdateStopStatusAsync(
            driverUser.Id, driver.Id, route.Id, stop2.Id,
            new DriverStopStatusUpdateRequest(RouteStopStatus.Skipped));
        Assert.False(skipRes.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, skipRes.StatusCode);
        Assert.Empty(notifier.Events);

        // 3. RoutesController UpdateStop(Skipped) on InProgress route fails when RouteStopSkipped alert fails -> no SignalR
        var trackedStop2 = await db.RouteStops.SingleAsync(s => s.Id == stop2.Id);
        trackedStop2.Status = RouteStopStatus.Pending;
        await db.SaveChangesAsync();

        var routesCtrl = new RoutesController(db, failingAlerts, notifier);
        var routesSkipRes = await routesCtrl.UpdateStop(route.Id, stop2.Id, new UpdateRouteStopRequest
        {
            StopName = stop2.StopName,
            Destination = stop2.Destination,
            SequenceNumber = stop2.SequenceNumber,
            Status = RouteStopStatus.Skipped
        });
        var objRes = Assert.IsType<ObjectResult>(routesSkipRes.Result);
        Assert.Equal(StatusCodes.Status409Conflict, objRes.StatusCode);
        Assert.Empty(notifier.Events);
    }

    [Fact]
    public async Task DispatchedLoadPlan_EnforcesExpandedLockAcrossControllersAndService_WhileDraftAndProgressionRemainAllowed()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

        var truck1 = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-H1",
            RegistrationNumber = "TN-20-2001",
            TruckType = "Box Truck",
            Length = 6m,
            Width = 2.4m,
            Height = 2.4m,
            MaxWeightCapacity = 1000m,
            Status = TruckStatus.Available
        };
        var truck2 = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-H2",
            RegistrationNumber = "TN-20-2002",
            TruckType = "Box Truck",
            Length = 6m,
            Width = 2.4m,
            Height = 2.4m,
            MaxWeightCapacity = 1000m,
            Status = TruckStatus.Available
        };
        var dispatchedParcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CT-DISP-001",
            Destination = "Trichy",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = 10m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Loading,
            TruckId = truck1.TruckCode
        };
        var draftParcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CT-DRAFT-001",
            Destination = "Erode",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = 10m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Received,
            TruckId = truck1.TruckCode
        };
        var dispatchedPlan = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-DISP-001",
            TruckId = truck1.Id,
            Status = LoadingPlanStatus.Dispatched,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        var draftPlan = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-DRAFT-001",
            TruckId = truck1.Id,
            Status = LoadingPlanStatus.Draft,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };

        db.Trucks.AddRange(truck1, truck2);
        db.Parcels.AddRange(dispatchedParcel, draftParcel);
        db.LoadingPlans.AddRange(dispatchedPlan, draftPlan);
        db.LoadingPlanItems.AddRange(
            new LoadingPlanItem { Id = Guid.NewGuid(), LoadingPlanId = dispatchedPlan.Id, ParcelId = dispatchedParcel.Id, IsPlaced = true },
            new LoadingPlanItem { Id = Guid.NewGuid(), LoadingPlanId = draftPlan.Id, ParcelId = draftParcel.Id, IsPlaced = true });
        await db.SaveChangesAsync();

        var controller = new ParcelsController(db);
        var regService = new ParcelRegistrationService(db, new StubImageStorage(), new ParcelDimensionService(), new StubDetectionService());

        UpdateParcelRequest BuildFor(Parcel p) => new()
        {
            TrackingNumber = p.TrackingNumber,
            Destination = p.Destination,
            LengthM = p.Length,
            WidthM = p.Width,
            HeightM = p.Height,
            WeightKg = p.Weight,
            DeliverySequence = p.DeliverySequence,
            Fragile = p.Fragile,
            Status = p.Status,
            TruckId = p.TruckId
        };

        // Dispatched plan blocks truck change
        var reqTruck = BuildFor(dispatchedParcel);
        reqTruck.TruckId = truck2.TruckCode;
        Assert.IsType<ConflictObjectResult>((await controller.Update(dispatchedParcel.Id, reqTruck)).Result);

        // Dispatched plan blocks physical/packing changes (dimensions, weight, fragile, deliverySequence)
        var reqDim = BuildFor(dispatchedParcel);
        reqDim.LengthM = 0.8m;
        Assert.IsType<ConflictObjectResult>((await controller.Update(dispatchedParcel.Id, reqDim)).Result);

        var reqWeight = BuildFor(dispatchedParcel);
        reqWeight.WeightKg = 20m;
        Assert.IsType<ConflictObjectResult>((await controller.Update(dispatchedParcel.Id, reqWeight)).Result);

        var reqFragile = BuildFor(dispatchedParcel);
        reqFragile.Fragile = true;
        Assert.IsType<ConflictObjectResult>((await controller.Update(dispatchedParcel.Id, reqFragile)).Result);

        var reqSeq = BuildFor(dispatchedParcel);
        reqSeq.DeliverySequence = 2;
        Assert.IsType<ConflictObjectResult>((await controller.Update(dispatchedParcel.Id, reqSeq)).Result);

        // Dispatched plan blocks status regression to Received or Sorted
        var reqRecv = BuildFor(dispatchedParcel);
        reqRecv.Status = ParcelStatus.Received;
        Assert.IsType<ConflictObjectResult>((await controller.Update(dispatchedParcel.Id, reqRecv)).Result);

        var reqSorted = BuildFor(dispatchedParcel);
        reqSorted.Status = ParcelStatus.Sorted;
        Assert.IsType<ConflictObjectResult>((await controller.Update(dispatchedParcel.Id, reqSorted)).Result);

        // Dispatched plan blocks physical changes via ParcelRegistrationService.UpdateMeasurementsAsync
        await Assert.ThrowsAsync<ParcelRegistrationConflictException>(() =>
            regService.UpdateMeasurementsAsync(dispatchedParcel.Id, new UpdateEstimatedDimensionsRequest
            {
                LengthM = 0.9m,
                WidthM = dispatchedParcel.Width,
                HeightM = dispatchedParcel.Height,
                WeightKg = dispatchedParcel.Weight,
                Fragile = dispatchedParcel.Fragile
            }));

        // Legitimate status progression (Loading -> Loaded) with unchanged truck/physical fields succeeds
        var reqLoaded = BuildFor(dispatchedParcel);
        reqLoaded.Status = ParcelStatus.Loaded;
        var loadedRes = await controller.Update(dispatchedParcel.Id, reqLoaded);
        Assert.Null(loadedRes.Result);
        Assert.Equal(ParcelStatus.Loaded, loadedRes.Value!.Status);

        // Draft loading plan still allows truck reassignment and physical edits
        var reqDraftEdit = BuildFor(draftParcel);
        reqDraftEdit.TruckId = truck2.TruckCode;
        reqDraftEdit.WeightKg = 15m;
        var draftRes = await controller.Update(draftParcel.Id, reqDraftEdit);
        Assert.Null(draftRes.Result);
        Assert.Equal(truck2.TruckCode, draftRes.Value!.TruckId);
        Assert.Equal(15m, draftRes.Value.WeightKg);
    }

    [Fact]
    public async Task RoutesController_ReportDeliveryException_RecordsAdministratorActorAndHistory()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var admin = await Stage2ATestHost.SeedUserAsync(scope, "adm-b9@example.test", AppRole.Administrator);
        var (_, route, stop1, _, parcel1) = SeedTruckRouteAndStops(db);

        var routesCtrl = new RoutesController(db, alerts)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = await factory.CreateAsync(admin) }
            }
        };

        var res = await routesCtrl.ReportDeliveryException(
            route.Id, stop1.Id, parcel1.Id,
            new ReportDeliveryExceptionRequest { Reason = "Address unreachable" });
        var alert = Assert.IsType<AlertDetailResponse>(Assert.IsType<CreatedResult>(res.Result).Value);

        Assert.Equal(UserRole.SystemAdministrator, alert.CreatedByRole);
        Assert.Equal(admin.Id, alert.CreatedByUserId);

        var history = await db.AlertActivityHistory.AsNoTracking()
            .SingleAsync(h => h.AlertId == alert.Id && h.Action == AlertAction.Created);
        Assert.Equal(UserRole.SystemAdministrator, history.ActorRole);
        Assert.Equal(admin.Id, history.ActorUserId);
        Assert.Equal("adm-b9@example.test", history.ActorDisplayName);
    }

    [Fact]
    public async Task DriverPortal_StopCompletion_PreservesExceptionParcelStatus()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var portal = new DriverPortalService(db, rules, alerts);

        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverUser = await Stage2ATestHost.SeedUserAsync(scope, "drv-exc-pres@example.test", AppRole.Driver, driverId: driver.Id);
        var (truck, route, stop1, _, loadingParcel) = SeedTruckRouteAndStops(db, parcelWeight: 20m);

        var exceptionParcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CT-EXC-KEEP",
            Destination = stop1.Destination,
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 10m,
            DeliverySequence = 1,
            Status = ParcelStatus.Exception,
            TruckId = truck.TruckCode
        };
        db.Parcels.Add(exceptionParcel);
        db.RouteStopParcels.Add(new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop1.Id,
            ParcelId = exceptionParcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        });
        db.DriverAssignments.Add(new DriverAssignment
        {
            Id = Guid.NewGuid(),
            DriverId = driver.Id,
            TruckId = truck.Id,
            IsActive = true,
            AssignedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var res = await portal.UpdateStopStatusAsync(
            driverUser.Id, driver.Id, route.Id, stop1.Id,
            new DriverStopStatusUpdateRequest(RouteStopStatus.Completed));
        Assert.True(res.Succeeded);

        Assert.Equal(ParcelStatus.Delivered, (await db.Parcels.AsNoTracking().SingleAsync(p => p.Id == loadingParcel.Id)).Status);
        Assert.Equal(ParcelStatus.Exception, (await db.Parcels.AsNoTracking().SingleAsync(p => p.Id == exceptionParcel.Id)).Status);
    }

    [Fact]
    public async Task DriverPortal_SkipOnPlannedRouteRaisesNoAlert_AndMixedCompletedPlusSkippedBecomesCompleted()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var rules = scope.ServiceProvider.GetRequiredService<LoginAccountRules>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var portal = new DriverPortalService(db, rules, alerts);

        var driver = Stage2ATestHost.SeedDriver(scope, active: true);
        var driverUser = await Stage2ATestHost.SeedUserAsync(scope, "drv-mix@example.test", AppRole.Driver, driverId: driver.Id);
        var (truck, route, stop1, stop2, _) = SeedTruckRouteAndStops(db, routeStatus: RouteStatus.Planned);

        db.DriverAssignments.Add(new DriverAssignment
        {
            Id = Guid.NewGuid(),
            DriverId = driver.Id,
            TruckId = truck.Id,
            IsActive = true,
            AssignedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        // Skipping empty Stop 2 on a Planned route raises NO RouteStopSkipped alert and keeps route Planned
        var skipPlanned = await portal.UpdateStopStatusAsync(
            driverUser.Id, driver.Id, route.Id, stop2.Id,
            new DriverStopStatusUpdateRequest(RouteStopStatus.Skipped));
        Assert.True(skipPlanned.Succeeded);
        Assert.Equal(RouteStatus.Planned, (await db.Routes.AsNoTracking().SingleAsync(r => r.Id == route.Id)).Status);
        Assert.False(await db.Alerts.AnyAsync(a => a.AlertType == AlertType.RouteStopSkipped && a.RouteId == route.Id));

        // Completing Stop 1 now finishes all stops (1 Completed + 1 Skipped) -> route becomes Completed
        var completeStop1 = await portal.UpdateStopStatusAsync(
            driverUser.Id, driver.Id, route.Id, stop1.Id,
            new DriverStopStatusUpdateRequest(RouteStopStatus.Completed));
        Assert.True(completeStop1.Succeeded);
        Assert.Equal(RouteStatus.Completed, (await db.Routes.AsNoTracking().SingleAsync(r => r.Id == route.Id)).Status);
    }

    [Fact]
    public async Task RoutesController_UpdateStop_DoesNotOverwriteAlreadyDeliveredParcels()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var controller = new RoutesController(db, alerts);

        var (truck, route, stop1, _, loadingParcel) = SeedTruckRouteAndStops(db, routeStatus: RouteStatus.Planned);
        var deliveredParcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CT-DELIV-HIST",
            Destination = "Original Delivered Address",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 5m,
            DeliverySequence = 1,
            Status = ParcelStatus.Delivered,
            TruckId = truck.TruckCode
        };
        db.Parcels.Add(deliveredParcel);
        db.RouteStopParcels.Add(new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop1.Id,
            ParcelId = deliveredParcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var updateRes = await controller.UpdateStop(route.Id, stop1.Id, new UpdateRouteStopRequest
        {
            StopName = "Stop Alpha Renamed",
            Destination = "New Stop Destination",
            SequenceNumber = 5,
            Status = RouteStopStatus.Pending
        });
        Assert.NotNull(updateRes.Value);

        var updatedLoading = await db.Parcels.AsNoTracking().SingleAsync(p => p.Id == loadingParcel.Id);
        Assert.Equal("New Stop Destination", updatedLoading.Destination);
        Assert.Equal(5, updatedLoading.DeliverySequence);

        var untouchedDelivered = await db.Parcels.AsNoTracking().SingleAsync(p => p.Id == deliveredParcel.Id);
        Assert.Equal("Original Delivered Address", untouchedDelivered.Destination);
        Assert.Equal(1, untouchedDelivered.DeliverySequence);
    }
}
