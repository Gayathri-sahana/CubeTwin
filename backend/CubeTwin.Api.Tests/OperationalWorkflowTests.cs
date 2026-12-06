using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using RouteEntity = CubeTwin.Api.Models.Route;

namespace CubeTwin.Api.Tests;

public class OperationalWorkflowTests
{
    private static CubeTwinDbContext CreateStrictInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static Truck SeedTruck(CubeTwinDbContext db, string code = "TRK-WF")
    {
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = code,
            RegistrationNumber = $"REG-{code}",
            TruckType = "Box Truck",
            Length = 5m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 500m,
            Status = TruckStatus.Available
        };
        db.Trucks.Add(truck);
        return truck;
    }

    private static Parcel SeedParcel(CubeTwinDbContext db, string tracking, string? truckCode = null)
    {
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = tracking,
            Destination = "Hub-Dest",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = 10m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Received,
            TruckId = truckCode,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.Parcels.Add(parcel);
        return parcel;
    }

    [Fact]
    public async Task OneActiveRoutePerTruck_BlocksSecondActiveRoute_AllowsAfterCompletedOrCancelled()
    {
        await using var db = CreateStrictInMemoryDb();
        var truck = SeedTruck(db, "TRK-1TO1");
        await db.SaveChangesAsync();

        var controller = new RoutesController(db, new AlertService(db));

        var firstRes = await controller.Create(new CreateRouteRequest
        {
            RouteCode = "RT-ACTIVE-1",
            RouteName = "First Active",
            TruckId = truck.Id,
            Status = RouteStatus.Planned
        });
        var first = Assert.IsType<RouteDetailResponse>(Assert.IsType<CreatedAtActionResult>(firstRes.Result).Value);

        // Second Planned/InProgress route on same truck is blocked (409 Conflict).
        var dupRes = await controller.Create(new CreateRouteRequest
        {
            RouteCode = "RT-ACTIVE-2",
            RouteName = "Second Active",
            TruckId = truck.Id,
            Status = RouteStatus.InProgress
        });
        Assert.IsType<ConflictObjectResult>(dupRes.Result);

        // Cancel first route -> historical Cancelled route allows a new active route on the same truck.
        await controller.Update(first.Id, new UpdateRouteRequest
        {
            RouteCode = first.RouteCode,
            RouteName = first.RouteName,
            TruckId = truck.Id,
            Status = RouteStatus.Cancelled
        });

        var secondRes = await controller.Create(new CreateRouteRequest
        {
            RouteCode = "RT-ACTIVE-2",
            RouteName = "Second Active",
            TruckId = truck.Id,
            Status = RouteStatus.Planned
        });
        Assert.IsType<CreatedAtActionResult>(secondRes.Result);
    }

    [Fact]
    public async Task SequentialDelivery_BlocksOutOfOrderStopCompletion_AllowsAfterCompletedOrExplicitSkip()
    {
        await using var db = CreateStrictInMemoryDb();
        var truck = SeedTruck(db, "TRK-SEQ");
        var p1 = SeedParcel(db, "PKG-SEQ-1", truck.TruckCode);
        var p2 = SeedParcel(db, "PKG-SEQ-2", truck.TruckCode);
        await db.SaveChangesAsync();

        var controller = new RoutesController(db, new AlertService(db));
        var route = Assert.IsType<RouteDetailResponse>(Assert.IsType<CreatedAtActionResult>(
            (await controller.Create(new CreateRouteRequest { RouteCode = "RT-SEQ", RouteName = "Sequential", TruckId = truck.Id })).Result).Value);

        var s1 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(
            (await controller.AddStop(route.Id, new CreateRouteStopRequest { StopName = "Stop 1", Destination = "D1", SequenceNumber = 1 })).Result).Value);
        var s2 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(
            (await controller.AddStop(route.Id, new CreateRouteStopRequest { StopName = "Stop 2", Destination = "D2", SequenceNumber = 2 })).Result).Value);
        var s3 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(
            (await controller.AddStop(route.Id, new CreateRouteStopRequest { StopName = "Stop 3", Destination = "D3", SequenceNumber = 3 })).Result).Value);

        await controller.AssignParcel(route.Id, s1.Id, p1.Id);
        await controller.AssignParcel(route.Id, s3.Id, p2.Id);

        // Attempting to complete Stop 2 or Stop 3 while Stop 1 is Pending fails (409 Conflict).
        var outOfOrder2 = await controller.UpdateStop(route.Id, s2.Id, new UpdateRouteStopRequest
        {
            StopName = s2.StopName, Destination = s2.Destination, SequenceNumber = 2, Status = RouteStopStatus.Completed
        });
        Assert.IsType<ConflictObjectResult>(outOfOrder2.Result);

        var outOfOrder3 = await controller.UpdateStop(route.Id, s3.Id, new UpdateRouteStopRequest
        {
            StopName = s3.StopName, Destination = s3.Destination, SequenceNumber = 3, Status = RouteStopStatus.Completed
        });
        Assert.IsType<ConflictObjectResult>(outOfOrder3.Result);

        // Complete Stop 1 -> p1 becomes Delivered.
        await controller.UpdateStop(route.Id, s1.Id, new UpdateRouteStopRequest
        {
            StopName = s1.StopName, Destination = s1.Destination, SequenceNumber = 1, Status = RouteStopStatus.Completed
        });
        Assert.Equal(ParcelStatus.Delivered, (await db.Parcels.AsNoTracking().FirstAsync(p => p.Id == p1.Id)).Status);

        // Stop 3 still blocked while Stop 2 is Pending.
        var stillBlocked3 = await controller.UpdateStop(route.Id, s3.Id, new UpdateRouteStopRequest
        {
            StopName = s3.StopName, Destination = s3.Destination, SequenceNumber = 3, Status = RouteStopStatus.Completed
        });
        Assert.IsType<ConflictObjectResult>(stillBlocked3.Result);

        // Explicitly skip Stop 2 (empty stop) -> now Stop 3 can be completed!
        await controller.UpdateStop(route.Id, s2.Id, new UpdateRouteStopRequest
        {
            StopName = s2.StopName, Destination = s2.Destination, SequenceNumber = 2, Status = RouteStopStatus.Skipped
        });
        var ok3 = await controller.UpdateStop(route.Id, s3.Id, new UpdateRouteStopRequest
        {
            StopName = s3.StopName, Destination = s3.Destination, SequenceNumber = 3, Status = RouteStopStatus.Completed
        });
        Assert.Equal(RouteStopStatus.Completed, ok3.Value!.Status);
        Assert.Equal(ParcelStatus.Delivered, (await db.Parcels.AsNoTracking().FirstAsync(p => p.Id == p2.Id)).Status);
    }

    [Fact]
    public async Task Reconcile_DoesNotDeliverStop2Parcels_WhenStop1IsStillPending()
    {
        await using var db = CreateStrictInMemoryDb();
        var truck = SeedTruck(db, "TRK-REC-SEQ");
        var p2 = SeedParcel(db, "PKG-REC-2", truck.TruckCode);

        var route = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-REC-SEQ",
            RouteName = "Out of Order Reconcile",
            TruckId = truck.Id,
            Status = RouteStatus.InProgress,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var s1 = new RouteStop
        {
            Id = Guid.NewGuid(), RouteId = route.Id, StopName = "S1", Destination = "D1", SequenceNumber = 1, Status = RouteStopStatus.Pending
        };
        var s2 = new RouteStop
        {
            Id = Guid.NewGuid(), RouteId = route.Id, StopName = "S2", Destination = "D2", SequenceNumber = 2, Status = RouteStopStatus.Completed
        };
        db.Routes.Add(route);
        db.RouteStops.AddRange(s1, s2);
        db.RouteStopParcels.Add(new RouteStopParcel { Id = Guid.NewGuid(), RouteStopId = s2.Id, ParcelId = p2.Id, AssignedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var controller = new RoutesController(db, new AlertService(db));
        await controller.Reconcile();

        Assert.Equal(ParcelStatus.Received, (await db.Parcels.AsNoTracking().FirstAsync(p => p.Id == p2.Id)).Status);
    }

    [Fact]
    public async Task ParcelsController_ReturnsRouteCodeViaRouteStopParcel_AndDoesNotInferFromTruckId()
    {
        await using var db = CreateStrictInMemoryDb();
        var truck = SeedTruck(db, "TRK-PR");
        // Parcel 1 is assigned to a route stop; Parcel 2 has TruckId set but NO route stop assignment.
        var pWithRoute = SeedParcel(db, "PKG-WITH-RT", truck.TruckCode);
        var pNoRoute = SeedParcel(db, "PKG-NO-RT", truck.TruckCode);
        await db.SaveChangesAsync();

        var routesCtrl = new RoutesController(db, new AlertService(db));
        var route = Assert.IsType<RouteDetailResponse>(Assert.IsType<CreatedAtActionResult>(
            (await routesCtrl.Create(new CreateRouteRequest { RouteCode = "RT-PR-1", RouteName = "Parcel Route", TruckId = truck.Id })).Result).Value);
        var s1 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(
            (await routesCtrl.AddStop(route.Id, new CreateRouteStopRequest { StopName = "Stop A", Destination = "DA", SequenceNumber = 1 })).Result).Value);
        await routesCtrl.AssignParcel(route.Id, s1.Id, pWithRoute.Id);

        var parcelsCtrl = new ParcelsController(db);
        var all = (await parcelsCtrl.GetAll()).Value!;
        Assert.Equal(2, all.Count);

        var withRtResp = all.Single(p => p.Id == pWithRoute.Id);
        Assert.Equal(route.Id, withRtResp.RouteId);
        Assert.Equal("RT-PR-1", withRtResp.RouteCode);
        Assert.Equal(s1.Id, withRtResp.RouteStopId);
        Assert.Equal(1, withRtResp.RouteStopSequence);

        // Parcel 2 shares the same TruckId, but has no RouteStopParcel -> must NOT infer RouteCode!
        var noRtResp = all.Single(p => p.Id == pNoRoute.Id);
        Assert.Null(noRtResp.RouteId);
        Assert.Null(noRtResp.RouteCode);
        Assert.Null(noRtResp.RouteStopId);

        var singleResp = (await parcelsCtrl.GetById(pWithRoute.Id)).Value!;
        Assert.Equal("RT-PR-1", singleResp.RouteCode);
        Assert.Equal(s1.Id, singleResp.RouteStopId);
    }

    [Fact]
    public async Task ParcelsController_AtomicRouteAssignmentAndReassignment_PersistsRollsBackAndRespectsLocks()
    {
        await using var db = CreateStrictInMemoryDb();
        var truck1 = SeedTruck(db, "TRK-104");
        var truck2 = SeedTruck(db, "TRK-205");
        var parcel = SeedParcel(db, "PKG-ATOM-1", truckCode: null);
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var routesCtrl = new RoutesController(db, alerts);
        var parcelsCtrl = new ParcelsController(db, alerts: alerts);

        var r1 = Assert.IsType<RouteDetailResponse>(Assert.IsType<CreatedAtActionResult>(
            (await routesCtrl.Create(new CreateRouteRequest { RouteCode = "MDU-CHN", RouteName = "Madurai-Chennai", TruckId = truck1.Id, Status = RouteStatus.InProgress })).Result).Value);
        var r1s1 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(
            (await routesCtrl.AddStop(r1.Id, new CreateRouteStopRequest { StopName = "tiruchy", Destination = "tiruchy hub", SequenceNumber = 1 })).Result).Value);
        var r1s3 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(
            (await routesCtrl.AddStop(r1.Id, new CreateRouteStopRequest { StopName = "pondi", Destination = "silver beach", SequenceNumber = 3 })).Result).Value);

        var r2 = Assert.IsType<RouteDetailResponse>(Assert.IsType<CreatedAtActionResult>(
            (await routesCtrl.Create(new CreateRouteRequest { RouteCode = "OTHER-RT", RouteName = "Other Truck", TruckId = truck2.Id })).Result).Value);
        var r2s1 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(
            (await routesCtrl.AddStop(r2.Id, new CreateRouteStopRequest { StopName = "other", Destination = "other dest", SequenceNumber = 1 })).Result).Value);

        // 1. Assign existing unassigned parcel to MDU-CHN Stop 3 via PUT /api/parcels/{id}
        var assignRes = await parcelsCtrl.Update(parcel.Id, new UpdateParcelRequest
        {
            TrackingNumber = parcel.TrackingNumber,
            Destination = "ignored",
            LengthM = 0.5m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 10m,
            DeliverySequence = 99,
            Fragile = false,
            Status = ParcelStatus.Received,
            TruckId = truck1.TruckCode,
            RouteId = r1.Id,
            RouteStopId = r1s3.Id,
            SyncRouteAssignment = true
        });
        var updated1 = Assert.IsType<ParcelResponse>(assignRes.Value);
        Assert.Equal("TRK-104", updated1.TruckId);
        Assert.Equal("MDU-CHN", updated1.RouteCode);
        Assert.Equal(r1s3.Id, updated1.RouteStopId);
        Assert.Equal(3, updated1.RouteStopSequence);
        Assert.Equal("silver beach", updated1.Destination);
        Assert.Equal(3, updated1.DeliverySequence);
        Assert.Equal(1, await db.RouteStopParcels.CountAsync(sp => sp.ParcelId == parcel.Id));

        // 2. Idempotent edit on same stop creates no duplicate RouteStopParcel
        await parcelsCtrl.Update(parcel.Id, new UpdateParcelRequest
        {
            TrackingNumber = parcel.TrackingNumber,
            Destination = "silver beach",
            LengthM = 0.6m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 12m,
            DeliverySequence = 3,
            Fragile = true,
            Status = ParcelStatus.Received,
            TruckId = truck1.TruckCode,
            RouteId = r1.Id,
            RouteStopId = r1s3.Id,
            SyncRouteAssignment = true
        });
        Assert.Equal(1, await db.RouteStopParcels.CountAsync(sp => sp.ParcelId == parcel.Id));

        // 3. Reassign to Stop 1 on same route
        var reassignRes = await parcelsCtrl.Update(parcel.Id, new UpdateParcelRequest
        {
            TrackingNumber = parcel.TrackingNumber,
            Destination = "tiruchy hub",
            LengthM = 0.6m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 12m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Received,
            TruckId = truck1.TruckCode,
            RouteId = r1.Id,
            RouteStopId = r1s1.Id,
            SyncRouteAssignment = true
        });
        var updated2 = Assert.IsType<ParcelResponse>(reassignRes.Value);
        Assert.Equal(r1s1.Id, updated2.RouteStopId);
        Assert.Equal(1, updated2.RouteStopSequence);
        Assert.Equal(1, await db.RouteStopParcels.CountAsync(sp => sp.ParcelId == parcel.Id));

        // 4. Reject stop belonging to another route (and verify parcel weight wasn't changed)
        var badStopRes = await parcelsCtrl.Update(parcel.Id, new UpdateParcelRequest
        {
            TrackingNumber = parcel.TrackingNumber,
            Destination = "bad",
            LengthM = 0.6m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 99m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Received,
            TruckId = truck1.TruckCode,
            RouteId = r1.Id,
            RouteStopId = r2s1.Id,
            SyncRouteAssignment = true
        });
        Assert.IsType<ObjectResult>(badStopRes.Result);
        Assert.Equal(12m, (await db.Parcels.AsNoTracking().FirstAsync(p => p.Id == parcel.Id)).Weight);

        // 5. Reject route belonging to another truck
        var badTruckRes = await parcelsCtrl.Update(parcel.Id, new UpdateParcelRequest
        {
            TrackingNumber = parcel.TrackingNumber,
            Destination = "bad",
            LengthM = 0.6m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 12m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Received,
            TruckId = truck1.TruckCode,
            RouteId = r2.Id,
            RouteStopId = r2s1.Id,
            SyncRouteAssignment = true
        });
        Assert.IsType<ConflictObjectResult>(badTruckRes.Result);

        // 6. Parcel locked in Confirmed LoadingPlan cannot be reassigned
        var lp = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-LOCK-1",
            TruckId = truck1.Id,
            RouteId = r1.Id,
            Status = LoadingPlanStatus.Confirmed,
            ParcelCount = 1,
            MaxWeightCapacityKg = 500m,
            TotalWeightKg = 12m
        };
        db.LoadingPlans.Add(lp);
        db.LoadingPlanItems.Add(new LoadingPlanItem
        {
            Id = Guid.NewGuid(),
            LoadingPlanId = lp.Id,
            ParcelId = parcel.Id,
            LoadingSequence = 1,
            IsPlaced = true
        });
        await db.SaveChangesAsync();

        var lockedRes = await parcelsCtrl.Update(parcel.Id, new UpdateParcelRequest
        {
            TrackingNumber = parcel.TrackingNumber,
            Destination = "silver beach",
            LengthM = 0.6m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 12m,
            DeliverySequence = 3,
            Fragile = false,
            Status = ParcelStatus.Loading,
            TruckId = truck1.TruckCode,
            RouteId = r1.Id,
            RouteStopId = r1s3.Id,
            SyncRouteAssignment = true
        });
        Assert.IsType<ConflictObjectResult>(lockedRes.Result);
    }
}
