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

public class RouteLifoLoadPlannerTests
{
    private static CubeTwinDbContext CreateStrictInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static Truck SeedTruck(CubeTwinDbContext db, string code = "TRK-LIFO", decimal l = 4m, decimal w = 2m, decimal h = 2m, decimal cap = 500m)
    {
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = code,
            RegistrationNumber = $"REG-{code}",
            TruckType = "Box Truck",
            Length = l,
            Width = w,
            Height = h,
            MaxWeightCapacity = cap,
            Status = TruckStatus.Available
        };
        db.Trucks.Add(truck);
        return truck;
    }

    private static Parcel SeedParcel(CubeTwinDbContext db, string tracking, decimal l, decimal w, decimal h, decimal kg, string? truckCode = null, bool fragile = false)
    {
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = tracking,
            Destination = "Stop-Dest",
            Length = l,
            Width = w,
            Height = h,
            Weight = kg,
            DeliverySequence = 1,
            Fragile = fragile,
            Status = ParcelStatus.Received,
            TruckId = truckCode,
            RegistrationMethod = RegistrationMethod.MANUAL,
            MeasurementStatus = MeasurementStatus.VERIFIED,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.Parcels.Add(parcel);
        return parcel;
    }

    [Fact]
    public void Pack_WithEnforceRouteLifo_PreventsStop1FromTuckingBehindStop2_WhenSimpleSortingWouldTrapIt()
    {
        var engine = new ExtremePointPackingService();
        // Truck: L=3500, W=2000, H=1000
        var truck = new PackingTruckInput
        {
            TruckId = Guid.NewGuid(),
            TruckCode = "TRK-TRAP",
            LengthMm = 3500m,
            WidthMm = 2000m,
            HeightMm = 1000m,
            MaxWeightCapacityKg = 500m,
            EnforceRouteLifo = true,
            TargetRouteId = Guid.NewGuid()
        };

        var stop3 = new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "S3", LengthMm = 1000m, WidthMm = 1000m, HeightMm = 1000m, WeightKg = 20m, DeliverySequence = 3 };
        // 1500x1500 square cannot fit in Z=[1000,2000] at any yaw, so it goes to X=[1000,2500], Z=[0,1500].
        var stop2 = new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "S2", LengthMm = 1500m, WidthMm = 1500m, HeightMm = 1000m, WeightKg = 20m, DeliverySequence = 2 };
        var stop1 = new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "S1", LengthMm = 1000m, WidthMm = 1000m, HeightMm = 1000m, WeightKg = 20m, DeliverySequence = 1 };

        // Without LIFO, (0, 0, 1000) has X=0 < 2500 so S1 tucks behind S2 (overlapping Z=[1000,1500]).
        var manualRes = engine.Pack(new PackingTruckInput
        {
            TruckId = truck.TruckId,
            TruckCode = truck.TruckCode,
            LengthMm = 3500m,
            WidthMm = 2000m,
            HeightMm = 1000m,
            MaxWeightCapacityKg = 500m,
            EnforceRouteLifo = false
        }, [stop3, stop2, stop1]);
        var manualS1 = manualRes.PlacedParcels.Single(p => p.ParcelId == stop1.ParcelId);
        Assert.Equal(0m, manualS1.PositionXMm);
        Assert.Equal(1000m, manualS1.PositionZMm);

        // With Route LIFO enabled, S1 must NOT be trapped at (0,0,1000); it must be placed at X=2500 (rear door).
        var lifoRes = engine.Pack(truck, [stop3, stop2, stop1]);
        var lifoS1 = lifoRes.PlacedParcels.Single(p => p.ParcelId == stop1.ParcelId);
        Assert.Equal(2500m, lifoS1.PositionXMm);
        Assert.Equal(0m, lifoS1.PositionZMm);
    }

    [Fact]
    public void Pack_WithEnforceRouteLifo_AllowsDifferentLateralLanesAndSameStopStacking()
    {
        var engine = new ExtremePointPackingService();
        var truck = new PackingTruckInput
        {
            TruckId = Guid.NewGuid(),
            TruckCode = "TRK-LANES",
            LengthMm = 2000m,
            WidthMm = 2000m,
            HeightMm = 2000m,
            MaxWeightCapacityKg = 500m,
            EnforceRouteLifo = true,
            TargetRouteId = Guid.NewGuid()
        };

        var s2a = new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "S2A", LengthMm = 1000m, WidthMm = 1000m, HeightMm = 1000m, WeightKg = 20m, DeliverySequence = 2 };
        var s2b = new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "S2B", LengthMm = 1000m, WidthMm = 1000m, HeightMm = 1000m, WeightKg = 20m, DeliverySequence = 2 };
        var s1 = new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "S1", LengthMm = 1000m, WidthMm = 1000m, HeightMm = 1000m, WeightKg = 20m, DeliverySequence = 1 };

        var res = engine.Pack(truck, [s2a, s2b, s1]);
        Assert.Equal(3, res.PlacedParcels.Count);
        Assert.Empty(res.UnplacedParcels);
    }

    [Fact]
    public void Pack_WithEnforceRouteLifo_AllowsEarlierStopOnTopOfNonFragileLaterStop_ButBlocksLaterStopOnTopOfEarlierStop()
    {
        var engine = new ExtremePointPackingService();
        var routeId = Guid.NewGuid();

        // Earlier stop (1) placed on top of non-fragile later stop (2) obstacle is allowed.
        var truckAllowed = new PackingTruckInput
        {
            TruckId = Guid.NewGuid(),
            TruckCode = "TRK-TOP-OK",
            LengthMm = 1000m,
            WidthMm = 1000m,
            HeightMm = 2000m,
            MaxWeightCapacityKg = 500m,
            EnforceRouteLifo = true,
            TargetRouteId = routeId,
            ExistingObstacles =
            [
                new OccupiedSpaceInput
                {
                    PositionXMm = 0m, PositionYMm = 0m, PositionZMm = 0m,
                    OrientedLengthMm = 1000m, OrientedWidthMm = 1000m, OrientedHeightMm = 1000m,
                    Fragile = false, RouteId = routeId, StopSequence = 2
                }
            ]
        };
        var okRes = engine.Pack(truckAllowed,
        [
            new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "S1-TOP", LengthMm = 1000m, WidthMm = 1000m, HeightMm = 1000m, WeightKg = 10m, DeliverySequence = 1 }
        ]);
        var placedTop = Assert.Single(okRes.PlacedParcels);
        Assert.Equal(1000m, placedTop.PositionYMm);

        // Later stop (2) cannot be placed on top of existing earlier stop (1) obstacle.
        var truckBlocked = new PackingTruckInput
        {
            TruckId = Guid.NewGuid(),
            TruckCode = "TRK-TOP-BAD",
            LengthMm = 1000m,
            WidthMm = 1000m,
            HeightMm = 2000m,
            MaxWeightCapacityKg = 500m,
            EnforceRouteLifo = true,
            TargetRouteId = routeId,
            ExistingObstacles =
            [
                new OccupiedSpaceInput
                {
                    PositionXMm = 0m, PositionYMm = 0m, PositionZMm = 0m,
                    OrientedLengthMm = 1000m, OrientedWidthMm = 1000m, OrientedHeightMm = 1000m,
                    Fragile = false, RouteId = routeId, StopSequence = 1
                }
            ]
        };
        var badRes = engine.Pack(truckBlocked,
        [
            new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "S2-OVER-S1", LengthMm = 1000m, WidthMm = 1000m, HeightMm = 1000m, WeightKg = 10m, DeliverySequence = 2 }
        ]);
        var unplaced = Assert.Single(badRes.UnplacedParcels);
        Assert.Equal(UnplacedReason.LifoAccessibilityViolation, unplaced.Reason);
    }

    [Fact]
    public void Pack_WithEnforceRouteLifo_TreatsOtherRouteManualAndUnsequencedObstaclesAsImmovableBarriers()
    {
        var engine = new ExtremePointPackingService();
        var targetRouteId = Guid.NewGuid();
        var otherRouteId = Guid.NewGuid();

        // Truck L=2000, W=1000, H=1000. Immovable obstacle sits at X=[1000,2000] (rear half).
        // Empty space exists behind it at X=[0,1000], but placing a target-route parcel there would trap it behind immovable cargo.
        foreach (var (obsRouteId, obsSeq) in new (Guid?, int?)[] { (null, null), (otherRouteId, 1), (targetRouteId, null) })
        {
            var truck = new PackingTruckInput
            {
                TruckId = Guid.NewGuid(),
                TruckCode = "TRK-IMMOVABLE",
                LengthMm = 2000m,
                WidthMm = 1000m,
                HeightMm = 1000m,
                MaxWeightCapacityKg = 500m,
                EnforceRouteLifo = true,
                TargetRouteId = targetRouteId,
                ExistingObstacles =
                [
                    new OccupiedSpaceInput
                    {
                        PositionXMm = 1000m, PositionYMm = 0m, PositionZMm = 0m,
                        OrientedLengthMm = 1000m, OrientedWidthMm = 1000m, OrientedHeightMm = 1000m,
                        Fragile = false, RouteId = obsRouteId, StopSequence = obsSeq
                    }
                ]
            };

            var res = engine.Pack(truck,
            [
                new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "TRAPPED", LengthMm = 1000m, WidthMm = 1000m, HeightMm = 1000m, WeightKg = 10m, DeliverySequence = 1 }
            ]);
            var unplaced = Assert.Single(res.UnplacedParcels);
            Assert.Equal(UnplacedReason.LifoAccessibilityViolation, unplaced.Reason);
        }
    }

    [Fact]
    public async Task RoutesController_AllowsPrePlanAssignment_AndProtectsConfirmedPlansFromResequencingUnassignmentAndCancellation()
    {
        await using var db = CreateStrictInMemoryDb();
        var truck = SeedTruck(db, "TRK-PROT");
        // Unassigned parcel (TruckId == null).
        var p1 = SeedParcel(db, "PKG-PRE-1", 0.5m, 0.5m, 0.5m, 10m, truckCode: null);
        var p2 = SeedParcel(db, "PKG-PRE-2", 0.5m, 0.5m, 0.5m, 10m, truckCode: null);
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var routesCtrl = new RoutesController(db, alerts);
        var loadPlanSvc = new LoadPlanService(db, new ExtremePointPackingService(), alerts: alerts);

        // 1. Create Planned route & 2 stops.
        var route = Assert.IsType<RouteDetailResponse>(Assert.IsType<CreatedAtActionResult>(
            (await routesCtrl.Create(new CreateRouteRequest { RouteCode = "RT-PROT", RouteName = "Protected Route", TruckId = truck.Id, Status = RouteStatus.Planned })).Result).Value);
        var s1 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(
            (await routesCtrl.AddStop(route.Id, new CreateRouteStopRequest { StopName = "Stop 1", Destination = "D1", SequenceNumber = 1 })).Result).Value);
        var s2 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(
            (await routesCtrl.AddStop(route.Id, new CreateRouteStopRequest { StopName = "Stop 2", Destination = "D2", SequenceNumber = 2 })).Result).Value);

        // 2. Pre-plan AssignParcel succeeds for unassigned parcel and sets TruckId = TRK-PROT.
        var assignRes = await routesCtrl.AssignParcel(route.Id, s1.Id, p1.Id);
        Assert.IsType<CreatedResult>(assignRes.Result);
        await routesCtrl.AssignParcel(route.Id, s2.Id, p2.Id);
        Assert.Equal(truck.TruckCode, (await db.Parcels.AsNoTracking().FirstAsync(p => p.Id == p1.Id)).TruckId);

        // 3. Generate & Confirm Route-aware LoadPlan.
        var draft = await loadPlanSvc.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            RouteId = route.Id,
            IncludeAllEligible = true,
            SaveAsDraft = true
        });
        Assert.Equal(route.Id, draft.RouteId);
        var confirmed = await loadPlanSvc.ConfirmAsync(draft.Id!.Value);
        Assert.Equal(LoadingPlanStatus.Confirmed, confirmed.Status);

        // 4. Stop resequencing on confirmed plan is blocked (409 Conflict).
        var reseqRes = await routesCtrl.UpdateStop(route.Id, s1.Id, new UpdateRouteStopRequest
        {
            StopName = "Stop 1", Destination = "D1", SequenceNumber = 3, Status = RouteStopStatus.Pending
        });
        Assert.IsType<ConflictObjectResult>(reseqRes.Result);

        // 5. Unassigning parcel in confirmed plan is blocked (409 Conflict).
        var unassignRes = await routesCtrl.UnassignParcel(route.Id, s1.Id, p1.Id);
        Assert.IsType<ConflictObjectResult>(unassignRes);

        // 6. Cancelling Planned route with confirmed plan is blocked (409 Conflict).
        var cancelPlannedRes = await routesCtrl.Update(route.Id, new UpdateRouteRequest
        {
            RouteCode = "RT-PROT", RouteName = "Protected Route", TruckId = truck.Id, Status = RouteStatus.Cancelled
        });
        Assert.IsType<ConflictObjectResult>(cancelPlannedRes.Result);

        // 7. Transitioning to InProgress works, and cancelling InProgress route with confirmed plan is ALSO blocked (409 Conflict).
        await routesCtrl.Update(route.Id, new UpdateRouteRequest
        {
            RouteCode = "RT-PROT", RouteName = "Protected Route", TruckId = truck.Id, Status = RouteStatus.InProgress
        });
        var cancelInProgRes = await routesCtrl.Update(route.Id, new UpdateRouteRequest
        {
            RouteCode = "RT-PROT", RouteName = "Protected Route", TruckId = truck.Id, Status = RouteStatus.Cancelled
        });
        Assert.IsType<ConflictObjectResult>(cancelInProgRes.Result);
    }

    [Fact]
    public async Task LoadPlanService_ConfirmAsync_RejectsStaleDraft_WhenStopSequenceChangedOrRouteCancelled()
    {
        await using var db = CreateStrictInMemoryDb();
        var truck = SeedTruck(db, "TRK-STALE");
        var p1 = SeedParcel(db, "PKG-ST-1", 0.5m, 0.5m, 0.5m, 10m);
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var routesCtrl = new RoutesController(db, alerts);
        var loadPlanSvc = new LoadPlanService(db, new ExtremePointPackingService(), alerts: alerts);

        var route = Assert.IsType<RouteDetailResponse>(Assert.IsType<CreatedAtActionResult>(
            (await routesCtrl.Create(new CreateRouteRequest { RouteCode = "RT-STALE", RouteName = "Stale Test", TruckId = truck.Id })).Result).Value);
        var s1 = Assert.IsType<RouteStopResponse>(Assert.IsType<CreatedResult>(
            (await routesCtrl.AddStop(route.Id, new CreateRouteStopRequest { StopName = "Stop 1", Destination = "D1", SequenceNumber = 1 })).Result).Value);
        await routesCtrl.AssignParcel(route.Id, s1.Id, p1.Id);

        var draft = await loadPlanSvc.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            RouteId = route.Id,
            IncludeAllEligible = true,
            SaveAsDraft = true
        });

        // Change stop sequence while plan is still Draft.
        await routesCtrl.UpdateStop(route.Id, s1.Id, new UpdateRouteStopRequest
        {
            StopName = "Stop 1", Destination = "D1", SequenceNumber = 5, Status = RouteStopStatus.Pending
        });

        await Assert.ThrowsAsync<LoadPlanConflictException>(() => loadPlanSvc.ConfirmAsync(draft.Id!.Value));

        // Regenerate on updated sequence, then cancel route before confirm -> ConfirmAsync must reject.
        var draft2 = await loadPlanSvc.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            RouteId = route.Id,
            IncludeAllEligible = true,
            SaveAsDraft = true
        });
        await routesCtrl.Update(route.Id, new UpdateRouteRequest
        {
            RouteCode = "RT-STALE", RouteName = "Stale Test", TruckId = truck.Id, Status = RouteStatus.Cancelled
        });

        await Assert.ThrowsAsync<LoadPlanConflictException>(() => loadPlanSvc.ConfirmAsync(draft2.Id!.Value));
    }
}
