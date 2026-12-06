using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CubeTwin.Api.Tests;

public class RoutesPhase2StabilizationTests
{
    private sealed class RecordingNotificationService : IControlTowerNotificationService
    {
        public List<ControlTowerUpdateEvent> Events { get; } = [];

        public Task PublishAsync(ControlTowerUpdateEvent updateEvent, CancellationToken ct = default)
        {
            Events.Add(updateEvent);
            return Task.CompletedTask;
        }
    }

    private static CubeTwinDbContext CreateStrictInMemoryDb()
    {
        // Intentionally NOT suppressing TransactionIgnoredWarning:
        // RoutesController, TrucksController, ParcelsController, and AlertService
        // must guard relational transactions with IsRelational().
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static Truck SeedTruck(CubeTwinDbContext db, string code, decimal capKg = 100m, TruckStatus status = TruckStatus.Available)
    {
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = code,
            RegistrationNumber = $"REG-{code}",
            TruckType = "Box Truck",
            Length = 5m,
            Width = 2.2m,
            Height = 2.2m,
            MaxWeightCapacity = capKg,
            Status = status
        };
        db.Trucks.Add(truck);
        return truck;
    }

    private static Parcel SeedParcel(
        CubeTwinDbContext db,
        string tracking,
        decimal weightKg,
        string? truckCode,
        ParcelStatus status = ParcelStatus.Loading,
        DateTime? updatedAtUtc = null)
    {
        var ts = updatedAtUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = tracking,
            Destination = "Hub-B",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = weightKg,
            DeliverySequence = 1,
            Fragile = false,
            Status = status,
            TruckId = truckCode,
            CreatedAtUtc = ts,
            UpdatedAtUtc = ts
        };
        db.Parcels.Add(parcel);
        return parcel;
    }

    [Fact]
    public async Task RouteSummaryAndDetail_ExcludeDeliveredParcelsFromAssignedAndRemainingWeight_WhileKeepingExceptionWeight()
    {
        await using var db = CreateStrictInMemoryDb();
        var truck = SeedTruck(db, "TRK-REM", capKg: 100m);

        var deliveredParcel = SeedParcel(db, "PKG-DEL", 40m, truck.TruckCode, ParcelStatus.Delivered);
        var exceptionParcel = SeedParcel(db, "PKG-EXC", 25m, truck.TruckCode, ParcelStatus.Exception);
        var pendingParcel = SeedParcel(db, "PKG-PEN", 15m, truck.TruckCode, ParcelStatus.Loading);
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var notifications = new RecordingNotificationService();
        var controller = new RoutesController(db, alerts, notifications);

        var createdRoute = await controller.Create(new CreateRouteRequest
        {
            RouteCode = "RT-REM-1",
            RouteName = "Remaining Weight Route",
            TruckId = truck.Id,
            Status = RouteStatus.InProgress
        });
        var routeId = Assert.IsType<CreatedAtActionResult>(createdRoute.Result).Value is RouteDetailResponse rd
            ? rd.Id
            : throw new InvalidOperationException();

        var stop1Res = await controller.AddStop(routeId, new CreateRouteStopRequest
        {
            StopName = "Stop 1",
            Destination = "Zone 1",
            SequenceNumber = 1,
            Status = RouteStopStatus.Arrived
        });
        var stop1 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(stop1Res.Result).Value);

        var stop2Res = await controller.AddStop(routeId, new CreateRouteStopRequest
        {
            StopName = "Stop 2",
            Destination = "Zone 2",
            SequenceNumber = 2,
            Status = RouteStopStatus.Pending
        });
        var stop2 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(stop2Res.Result).Value);

        // Assign pending (15kg) & exception (25kg) to stop 1/2, plus simulate a parcel completed on stop 1.
        await controller.AssignParcel(routeId, stop1.Id, pendingParcel.Id);
        await controller.AssignParcel(routeId, stop2.Id, exceptionParcel.Id);

        // Link the already-Delivered parcel directly to stop 1 (as if stop 1 had a prior delivered parcel).
        db.RouteStopParcels.Add(new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop1.Id,
            ParcelId = deliveredParcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        // Active assigned weight = 15 (Loading) + 25 (Exception) = 40 kg; 40 kg Delivered is excluded.
        // RemainingWeight = 100 - 40 = 60 kg.
        var allResult = await controller.GetAll();
        var summary = Assert.Single(allResult.Value!);
        Assert.Equal(3, summary.ParcelCount);
        Assert.Equal(40m, summary.AssignedWeight);
        Assert.Equal(60m, summary.RemainingWeight);

        var detailResult = await controller.GetById(routeId);
        var detail = detailResult.Value!;
        Assert.Equal(40m, detail.AssignedWeight);
        Assert.Equal(60m, detail.RemainingWeight);

        var s1 = detail.Stops.Single(s => s.Id == stop1.Id);
        Assert.Equal(2, s1.ParcelCount);
        Assert.Equal(15m, s1.AssignedWeight);

        var s2 = detail.Stops.Single(s => s.Id == stop2.Id);
        Assert.Equal(1, s2.ParcelCount);
        Assert.Equal(25m, s2.AssignedWeight);
    }

    [Fact]
    public async Task RouteLifecycle_UpdatesParcelUpdatedAtUtc_WorksOnStrictInMemory_AndPublishesSignalREvents()
    {
        await using var db = CreateStrictInMemoryDb();
        var truck = SeedTruck(db, "TRK-LIFE", capKg: 100m);
        var initialTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var p1 = SeedParcel(db, "PKG-LIFE-1", 20m, truck.TruckCode, ParcelStatus.Loading, initialTime);
        var p2 = SeedParcel(db, "PKG-LIFE-2", 30m, truck.TruckCode, ParcelStatus.Loading, initialTime);
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var notifications = new RecordingNotificationService();
        var controller = new RoutesController(db, alerts, notifications);

        // 1. Create route -> RouteCreated
        var createRes = await controller.Create(new CreateRouteRequest
        {
            RouteCode = "RT-LIFE",
            RouteName = "Lifecycle Route",
            TruckId = truck.Id,
            Status = RouteStatus.Planned
        });
        var route = Assert.IsType<RouteDetailResponse>(Assert.IsType<CreatedAtActionResult>(createRes.Result).Value);
        Assert.Contains(notifications.Events, e => e.EventType == "RouteCreated" && e.EntityId == route.Id);

        // 2. Add stops -> RouteStopCreated
        var s1Res = await controller.AddStop(route.Id, new CreateRouteStopRequest
        {
            StopName = "Alpha",
            Destination = "D1",
            SequenceNumber = 1
        });
        var s1 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(s1Res.Result).Value);

        var s2Res = await controller.AddStop(route.Id, new CreateRouteStopRequest
        {
            StopName = "Beta",
            Destination = "D2",
            SequenceNumber = 2
        });
        var s2 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(s2Res.Result).Value);
        Assert.Equal(2, notifications.Events.Count(e => e.EventType == "RouteStopCreated"));

        // 3. Assign & unassign -> RouteParcelAssigned / RouteParcelUnassigned
        await controller.AssignParcel(route.Id, s1.Id, p1.Id);
        await controller.AssignParcel(route.Id, s2.Id, p2.Id);
        Assert.Equal(2, notifications.Events.Count(e => e.EventType == "RouteParcelAssigned"));

        await controller.UnassignParcel(route.Id, s2.Id, p2.Id);
        Assert.Contains(notifications.Events, e => e.EventType == "RouteParcelUnassigned");

        // Re-assign p2 to s2 for delivery exception test.
        await controller.AssignParcel(route.Id, s2.Id, p2.Id);

        // 4. Complete stop 1 -> marks p1 Delivered, updates UpdatedAtUtc, emits RouteStopCompleted
        await controller.UpdateStop(route.Id, s1.Id, new UpdateRouteStopRequest
        {
            StopName = "Alpha",
            Destination = "D1",
            SequenceNumber = 1,
            Status = RouteStopStatus.Completed
        });
        var updatedP1 = await db.Parcels.AsNoTracking().FirstAsync(p => p.Id == p1.Id);
        Assert.Equal(ParcelStatus.Delivered, updatedP1.Status);
        Assert.True(updatedP1.UpdatedAtUtc > initialTime);
        Assert.Contains(notifications.Events, e => e.EventType == "RouteStopCompleted");

        // 5. Report delivery exception on p2 -> marks Exception, updates UpdatedAtUtc, emits ParcelDeliveryException
        var exRes = await controller.ReportDeliveryException(route.Id, s2.Id, p2.Id, new ReportDeliveryExceptionRequest
        {
            Reason = "Customer unavailable",
            ActorDisplayName = "Driver A"
        });
        Assert.IsType<CreatedResult>(exRes.Result);
        var updatedP2 = await db.Parcels.AsNoTracking().FirstAsync(p => p.Id == p2.Id);
        Assert.Equal(ParcelStatus.Exception, updatedP2.Status);
        Assert.True(updatedP2.UpdatedAtUtc > initialTime);
        Assert.Contains(notifications.Events, e => e.EventType == "ParcelDeliveryException");

        // 6. Create & delete an empty Planned route -> RouteDeleted, and delete stop -> RouteStopDeleted
        var tempTruck = SeedTruck(db, "TRK-TEMP", 50m);
        await db.SaveChangesAsync();
        var tempRes = await controller.Create(new CreateRouteRequest
        {
            RouteCode = "RT-TEMP",
            RouteName = "Temp Route",
            TruckId = tempTruck.Id
        });
        var tempRoute = Assert.IsType<RouteDetailResponse>(Assert.IsType<CreatedAtActionResult>(tempRes.Result).Value);
        var tempStop = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(
            (await controller.AddStop(tempRoute.Id, new CreateRouteStopRequest
            {
                StopName = "Temp Stop",
                Destination = "Tmp",
                SequenceNumber = 1
            })).Result).Value);

        await controller.DeleteStop(tempRoute.Id, tempStop.Id);
        Assert.Contains(notifications.Events, e => e.EventType == "RouteStopDeleted");

        await controller.Delete(tempRoute.Id);
        Assert.Contains(notifications.Events, e => e.EventType == "RouteDeleted" && e.EntityId == tempRoute.Id);
    }

    [Fact]
    public async Task Reconcile_UpdatesCompletedStopParcelsUpdatedAtUtc_AndEmitsRoutesReconciledOnlyWhenChanged()
    {
        await using var db = CreateStrictInMemoryDb();
        var truck = SeedTruck(db, "TRK-REC", capKg: 100m);
        var oldTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var parcel = SeedParcel(db, "PKG-REC-1", 10m, truck.TruckCode, ParcelStatus.Loading, oldTime);

        var route = new CubeTwin.Api.Models.Route
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-REC",
            RouteName = "Reconcile Route",
            TruckId = truck.Id,
            Status = RouteStatus.Planned,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var stop = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            StopName = "Stop 1",
            Destination = "Dest",
            SequenceNumber = 1,
            Status = RouteStopStatus.Completed
        };
        db.Routes.Add(route);
        db.RouteStops.Add(stop);
        db.RouteStopParcels.Add(new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop.Id,
            ParcelId = parcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var notifications = new RecordingNotificationService();
        var controller = new RoutesController(db, new AlertService(db), notifications);

        await controller.Reconcile();

        var reconciledParcel = await db.Parcels.AsNoTracking().FirstAsync(p => p.Id == parcel.Id);
        var reconciledRoute = await db.Routes.AsNoTracking().FirstAsync(r => r.Id == route.Id);
        Assert.Equal(ParcelStatus.Delivered, reconciledParcel.Status);
        Assert.True(reconciledParcel.UpdatedAtUtc > oldTime);
        Assert.Equal(RouteStatus.Completed, reconciledRoute.Status);
        Assert.Single(notifications.Events, e => e.EventType == "RoutesReconciled");

        // Second idempotent reconcile should not emit another SignalR event.
        await controller.Reconcile();
        Assert.Single(notifications.Events, e => e.EventType == "RoutesReconciled");
    }

    [Fact]
    public async Task FailedRouteOperations_DoNotEmitSignalREvents_AndEnforceCapacityAndMaintenanceRules()
    {
        await using var db = CreateStrictInMemoryDb();
        var maintTruck = SeedTruck(db, "TRK-MAINT", 100m, TruckStatus.Maintenance);
        var activeTruck = SeedTruck(db, "TRK-ACT", 50m, TruckStatus.Available);
        var heavyParcel = SeedParcel(db, "PKG-HEAVY", 60m, activeTruck.TruckCode, ParcelStatus.Loading);
        await db.SaveChangesAsync();

        var notifications = new RecordingNotificationService();
        var controller = new RoutesController(db, new AlertService(db), notifications);

        // 1. Creating route on Maintenance truck fails -> no SignalR event.
        var maintRes = await controller.Create(new CreateRouteRequest
        {
            RouteCode = "RT-MAINT",
            RouteName = "Should Fail",
            TruckId = maintTruck.Id
        });
        Assert.IsType<ConflictObjectResult>(maintRes.Result);
        Assert.Empty(notifications.Events);

        // 2. Create valid route on activeTruck, then fail duplicate active route on same truck.
        var okRes = await controller.Create(new CreateRouteRequest
        {
            RouteCode = "RT-ACT-1",
            RouteName = "Active 1",
            TruckId = activeTruck.Id
        });
        var route = Assert.IsType<RouteDetailResponse>(Assert.IsType<CreatedAtActionResult>(okRes.Result).Value);

        var dupTruckRes = await controller.Create(new CreateRouteRequest
        {
            RouteCode = "RT-ACT-2",
            RouteName = "Should Fail",
            TruckId = activeTruck.Id
        });
        Assert.IsType<ConflictObjectResult>(dupTruckRes.Result);

        // 3. Assigning a parcel exceeding truck capacity fails -> no RouteParcelAssigned event.
        var stop = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(
            (await controller.AddStop(route.Id, new CreateRouteStopRequest
            {
                StopName = "S1",
                Destination = "D1",
                SequenceNumber = 1
            })).Result).Value);

        var overCapRes = await controller.AssignParcel(route.Id, stop.Id, heavyParcel.Id);
        Assert.IsType<ConflictObjectResult>(overCapRes.Result);
        Assert.DoesNotContain(notifications.Events, e => e.EventType == "RouteParcelAssigned");
    }
}
