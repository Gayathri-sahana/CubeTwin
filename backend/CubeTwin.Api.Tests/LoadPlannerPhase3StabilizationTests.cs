using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CubeTwin.Api.Tests;

public class LoadPlannerPhase3StabilizationTests
{
    private static CubeTwinDbContext CreateStrictInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static Truck SeedTruck(
        CubeTwinDbContext db,
        string code = "TRK-P3",
        decimal lengthM = 2m,
        decimal widthM = 1m,
        decimal heightM = 1m,
        decimal capKg = 100m)
    {
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = code,
            RegistrationNumber = $"REG-{code}",
            TruckType = "Box Truck",
            Length = lengthM,
            Width = widthM,
            Height = heightM,
            MaxWeightCapacity = capKg,
            Status = TruckStatus.Available
        };
        db.Trucks.Add(truck);
        return truck;
    }

    private static Parcel SeedParcel(
        CubeTwinDbContext db,
        string tracking,
        decimal lM,
        decimal wM,
        decimal hM,
        decimal weightKg,
        bool fragile = false,
        ParcelStatus status = ParcelStatus.Received,
        string? truckCode = null)
    {
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = tracking,
            Destination = "Hub-Z",
            Length = lM,
            Width = wM,
            Height = hM,
            Weight = weightKg,
            DeliverySequence = 1,
            Fragile = fragile,
            Status = status,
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
    public async Task GenerateAsync_IncludesConfirmedObstacles_PreventsOverlap_AndDeductsWeightOnce()
    {
        await using var db = CreateStrictInMemoryDb();
        // Truck is 2m x 1m x 1m, 100 kg max.
        var truck = SeedTruck(db, "TRK-OBS", lengthM: 2m, widthM: 1m, heightM: 1m, capKg: 100m);
        // Parcel A is 1m x 1m x 1m, 40 kg (takes X in [0, 1]).
        var pA = SeedParcel(db, "PKG-A", 1m, 1m, 1m, 40m);
        // Parcel B is 1m x 1m x 1m, 30 kg (must be placed at X = 1m, NOT overlapping A at X = 0m!).
        var pB = SeedParcel(db, "PKG-B", 1m, 1m, 1m, 30m);
        await db.SaveChangesAsync();

        var service = new LoadPlanService(db, new ExtremePointPackingService());

        var planA = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [pA.Id],
            SaveAsDraft = true
        });
        await service.ConfirmAsync(planA.Id!.Value);

        // Preview a second plan for Parcel B on the same truck.
        var previewB = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [pB.Id],
            SaveAsDraft = false
        });

        var placedB = Assert.Single(previewB.PlacedParcels);
        Assert.Equal(pB.Id, placedB.ParcelId);
        // Must NOT overlap Parcel A at (0,0,0) -> must be placed at X = 1.0m.
        Assert.Equal(1.0m, placedB.PositionXM);
        Assert.Equal(0m, placedB.PositionYM);
        Assert.Equal(0m, placedB.PositionZM);

        // Remaining weight must deduct A (40kg) + B (30kg) exactly once: 100 - 70 = 30 kg.
        Assert.Equal(30m, previewB.TotalWeightKg);
        Assert.Equal(30m, previewB.RemainingWeightCapacityKg);

        // Saving Draft and fetching via GetByIdAsync / GetAllAsync must also report 30 kg remaining.
        var draftB = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [pB.Id],
            SaveAsDraft = true
        });
        Assert.Equal(30m, draftB.RemainingWeightCapacityKg);

        var fetchedB = await service.GetByIdAsync(draftB.Id!.Value);
        Assert.NotNull(fetchedB);
        Assert.Equal(30m, fetchedB!.RemainingWeightCapacityKg);

        var all = await service.GetAllAsync();
        Assert.Equal(30m, all.Single(x => x.Id == draftB.Id).RemainingWeightCapacityKg);
    }

    [Fact]
    public async Task GenerateAsync_IgnoresDeliveredConfirmedObstacles_FreeingSpaceAndWeight()
    {
        await using var db = CreateStrictInMemoryDb();
        var truck = SeedTruck(db, "TRK-DEL-OBS", lengthM: 1m, widthM: 1m, heightM: 1m, capKg: 50m);
        var pA = SeedParcel(db, "PKG-DEL-A", 1m, 1m, 1m, 40m);
        var pB = SeedParcel(db, "PKG-NEW-B", 1m, 1m, 1m, 45m);
        await db.SaveChangesAsync();

        var service = new LoadPlanService(db, new ExtremePointPackingService());
        var planA = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [pA.Id],
            SaveAsDraft = true
        });
        await service.ConfirmAsync(planA.Id!.Value);

        // Mark Parcel A as Delivered -> its space and weight are now free.
        var parcelAEntity = await db.Parcels.FirstAsync(p => p.Id == pA.Id);
        parcelAEntity.Status = ParcelStatus.Delivered;
        await db.SaveChangesAsync();

        var planB = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [pB.Id],
            SaveAsDraft = false
        });

        var placedB = Assert.Single(planB.PlacedParcels);
        Assert.Equal(0m, placedB.PositionXM);
        Assert.Equal(5m, planB.RemainingWeightCapacityKg);
    }

    [Fact]
    public async Task ConfirmAsync_BlocksConflictingDraftsSharingTruckCapacityOrParcels()
    {
        await using var db = CreateStrictInMemoryDb();
        var truck = SeedTruck(db, "TRK-CONF", lengthM: 4m, widthM: 2m, heightM: 2m, capKg: 60m);
        var p1 = SeedParcel(db, "PKG-C1", 0.5m, 0.5m, 0.5m, 40m);
        var p2 = SeedParcel(db, "PKG-C2", 0.5m, 0.5m, 0.5m, 40m);
        await db.SaveChangesAsync();

        var service = new LoadPlanService(db, new ExtremePointPackingService());
        var draft1 = await service.GenerateAsync(new GenerateLoadPlanRequest { TruckId = truck.Id, ParcelIds = [p1.Id], SaveAsDraft = true });
        var draft2 = await service.GenerateAsync(new GenerateLoadPlanRequest { TruckId = truck.Id, ParcelIds = [p2.Id], SaveAsDraft = true });

        await service.ConfirmAsync(draft1.Id!.Value);

        // Re-confirming draft1 is rejected.
        await Assert.ThrowsAsync<LoadPlanConflictException>(() => service.ConfirmAsync(draft1.Id.Value));

        // Confirming draft2 exceeds remaining truck capacity (40 + 40 > 60).
        await Assert.ThrowsAsync<LoadPlanConflictException>(() => service.ConfirmAsync(draft2.Id!.Value));
    }

    [Fact]
    public void ExtremePointPackingService_ClassifiesNoValidSpaceVsUnsupportedPlacementAccurately()
    {
        var engine = new ExtremePointPackingService();

        // Scenario 1: Empty-air elevated candidate above a shorter parcel must report NoValidSpace, not UnsupportedPlacement.
        // Truck is 2000 x 1000 x 1000 mm.
        // Box 1 (1000x1000x1000) fills X=[0,1000], Y=[0,1000].
        // Box 2 (1000x1000x500) fills X=[1000,2000], Y=[0,500].
        // Box 3 (1000x1000x600) cannot fit in remaining Y=[500,1000] above Box 2, and has no floor space.
        var truck1 = new PackingTruckInput
        {
            TruckId = Guid.NewGuid(),
            TruckCode = "TRK-NOSPACE",
            LengthMm = 2000m,
            WidthMm = 1000m,
            HeightMm = 1000m,
            MaxWeightCapacityKg = 500m
        };
        var res1 = engine.Pack(truck1,
        [
            new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "B1", LengthMm = 1000m, WidthMm = 1000m, HeightMm = 1000m, WeightKg = 20m, DeliverySequence = 3 },
            new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "B2", LengthMm = 1000m, WidthMm = 1000m, HeightMm = 500m, WeightKg = 15m, DeliverySequence = 2 },
            new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "B3", LengthMm = 1000m, WidthMm = 1000m, HeightMm = 600m, WeightKg = 10m, DeliverySequence = 1 }
        ]);
        var unplaced1 = Assert.Single(res1.UnplacedParcels);
        Assert.Equal(UnplacedReason.NoValidSpace, unplaced1.Reason);

        // Scenario 2: Elevated candidate directly over a Fragile obstacle (from neighbor's top extreme point) reports UnsupportedPlacement.
        var truck2 = new PackingTruckInput
        {
            TruckId = Guid.NewGuid(),
            TruckCode = "TRK-UNSUP",
            LengthMm = 2000m,
            WidthMm = 1000m,
            HeightMm = 2000m,
            MaxWeightCapacityKg = 500m,
            ExistingObstacles =
            [
                new OccupiedSpaceInput { PositionXMm = 0m, PositionYMm = 0m, PositionZMm = 0m, OrientedLengthMm = 1000m, OrientedWidthMm = 1000m, OrientedHeightMm = 1000m, Fragile = false },
                new OccupiedSpaceInput { PositionXMm = 1000m, PositionYMm = 0m, PositionZMm = 0m, OrientedLengthMm = 1000m, OrientedWidthMm = 1000m, OrientedHeightMm = 1000m, Fragile = true },
                new OccupiedSpaceInput { PositionXMm = 0m, PositionYMm = 1000m, PositionZMm = 0m, OrientedLengthMm = 1000m, OrientedWidthMm = 1000m, OrientedHeightMm = 1000m, Fragile = false }
            ]
        };
        var res2 = engine.Pack(truck2,
        [
            new PackingParcelInput { ParcelId = Guid.NewGuid(), TrackingNumber = "TOP-BLOCKED", LengthMm = 1000m, WidthMm = 1000m, HeightMm = 1000m, WeightKg = 10m, DeliverySequence = 1, Fragile = false }
        ]);
        var unplaced2 = Assert.Single(res2.UnplacedParcels);
        Assert.Equal(UnplacedReason.UnsupportedPlacement, unplaced2.Reason);
    }
}
