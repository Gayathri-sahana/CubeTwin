using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CubeTwin.Api.Tests;

public class LoadPlanServiceTests
{
    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static Truck SeedTruck(CubeTwinDbContext db, string code = "TRK-LP-1", decimal lM = 2m, decimal wM = 1m, decimal hM = 1m, decimal capKg = 100m)
    {
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = code,
            RegistrationNumber = $"REG-{code}",
            TruckType = "Box Truck",
            Length = lM,
            Width = wM,
            Height = hM,
            MaxWeightCapacity = capKg,
            Status = TruckStatus.Available
        };
        db.Trucks.Add(truck);
        return truck;
    }

    private static Parcel SeedParcel(
        CubeTwinDbContext db,
        string tracking,
        decimal lM = 0.50m,
        decimal wM = 0.40m,
        decimal hM = 0.30m,
        decimal weightKg = 10m,
        int seq = 1,
        MeasurementStatus mStatus = MeasurementStatus.MANUAL,
        bool fragile = false)
    {
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = tracking,
            Destination = "Mumbai",
            Length = lM,
            Width = wM,
            Height = hM,
            Weight = weightKg,
            DeliverySequence = seq,
            Fragile = fragile,
            Status = ParcelStatus.Received,
            RegistrationMethod = RegistrationMethod.MANUAL,
            MeasurementStatus = mStatus
        };
        db.Parcels.Add(parcel);
        return parcel;
    }

    [Fact]
    public async Task Generate_PreviewOnly_DoesNotPersistPlan()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db);
        var p1 = SeedParcel(db, "LP-PREV-1");
        await db.SaveChangesAsync();

        var service = new LoadPlanService(db, new ExtremePointPackingService());
        var preview = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [p1.Id],
            SaveAsDraft = false
        });

        Assert.False(preview.IsSaved);
        Assert.Null(preview.Id);
        Assert.Single(preview.PlacedParcels);
        Assert.Empty(await db.LoadingPlans.ToListAsync());
    }

    [Fact]
    public async Task GenerateAndRetrieve_SavesDraftWithMetreCoordinates()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, lM: 3m, wM: 2m, hM: 2m, capKg: 200m);
        var p1 = SeedParcel(db, "LP-SAVE-1", lM: 0.50m, wM: 0.40m, hM: 0.30m, weightKg: 15);
        await db.SaveChangesAsync();

        var service = new LoadPlanService(db, new ExtremePointPackingService());
        var saved = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            IncludeAllEligible = true,
            SaveAsDraft = true
        });

        Assert.True(saved.IsSaved);
        Assert.NotNull(saved.Id);
        Assert.Equal(LoadingPlanStatus.Draft, saved.Status);
        Assert.Equal(3m, saved.TruckLengthM);
        Assert.Single(saved.PlacedParcels);

        var fetched = await service.GetByIdAsync(saved.Id!.Value);
        Assert.NotNull(fetched);
        Assert.Equal(saved.PlanCode, fetched.PlanCode);
        Assert.Single(fetched.PlacedParcels);

        var all = await service.GetAllAsync();
        Assert.Single(all);
    }

    [Fact]
    public async Task Confirm_AssignsOnlyPlacedParcels_LeavesUnplacedUnassigned()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "TRK-CONF", lM: 1m, wM: 1m, hM: 1m, capKg: 50m);
        var fits = SeedParcel(db, "P-FIT", lM: 0.50m, wM: 0.50m, hM: 0.50m, weightKg: 40, seq: 2);
        var tooHeavy = SeedParcel(db, "P-HEAVY", lM: 0.50m, wM: 0.50m, hM: 0.50m, weightKg: 20, seq: 1);
        await db.SaveChangesAsync();

        var service = new LoadPlanService(db, new ExtremePointPackingService());
        var draft = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [fits.Id, tooHeavy.Id],
            SaveAsDraft = true
        });

        Assert.Single(draft.PlacedParcels);
        Assert.Single(draft.UnplacedParcels);

        var confirmed = await service.ConfirmAsync(draft.Id!.Value);
        Assert.Equal(LoadingPlanStatus.Confirmed, confirmed.Status);

        var dbFit = await db.Parcels.SingleAsync(p => p.Id == fits.Id);
        var dbHeavy = await db.Parcels.SingleAsync(p => p.Id == tooHeavy.Id);
        Assert.Equal("TRK-CONF", dbFit.TruckId);
        Assert.Equal(ParcelStatus.Loading, dbFit.Status);
        Assert.Null(dbHeavy.TruckId);
        Assert.Equal(ParcelStatus.Received, dbHeavy.Status);
    }

    [Fact]
    public async Task Generate_RejectsDuplicateParcelAcrossActivePlans()
    {
        await using var db = CreateInMemoryDb();
        var t1 = SeedTruck(db, "TRK-1");
        var t2 = SeedTruck(db, "TRK-2");
        var p1 = SeedParcel(db, "P-DUP");
        await db.SaveChangesAsync();

        var service = new LoadPlanService(db, new ExtremePointPackingService());
        var plan1 = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = t1.Id,
            ParcelIds = [p1.Id],
            SaveAsDraft = true
        });
        await service.ConfirmAsync(plan1.Id!.Value);

        await Assert.ThrowsAsync<LoadPlanConflictException>(() =>
            service.GenerateAsync(new GenerateLoadPlanRequest
            {
                TruckId = t2.Id,
                ParcelIds = [p1.Id],
                SaveAsDraft = true
            }));
    }

    [Fact]
    public async Task Generate_ValidatesInvalidTruckAndUnverifiedParcels()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db);
        var pendingParcel = SeedParcel(db, "P-PEND", mStatus: MeasurementStatus.PENDING);
        await db.SaveChangesAsync();

        var service = new LoadPlanService(db, new ExtremePointPackingService());

        await Assert.ThrowsAsync<LoadPlanNotFoundException>(() =>
            service.GenerateAsync(new GenerateLoadPlanRequest
            {
                TruckId = Guid.NewGuid(),
                ParcelIds = [pendingParcel.Id]
            }));

        await Assert.ThrowsAsync<LoadPlanValidationException>(() =>
            service.GenerateAsync(new GenerateLoadPlanRequest
            {
                TruckId = truck.Id,
                ParcelIds = [pendingParcel.Id]
            }));

        await Assert.ThrowsAsync<LoadPlanValidationException>(() =>
            service.GenerateAsync(new GenerateLoadPlanRequest
            {
                TruckId = truck.Id,
                ParcelIds = [Guid.NewGuid()]
            }));
    }

    [Fact]
    public async Task Confirm_FailsAtomicallyWhenParcelReassignedBeforeConfirmation()
    {
        await using var db = CreateInMemoryDb();
        var truck1 = SeedTruck(db, "TRK-A", capKg: 100m);
        var p1 = SeedParcel(db, "P-RACE-1", weightKg: 20m);
        var p2 = SeedParcel(db, "P-RACE-2", weightKg: 20m);
        await db.SaveChangesAsync();

        var service = new LoadPlanService(db, new ExtremePointPackingService());
        var draft = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck1.Id,
            ParcelIds = [p1.Id, p2.Id],
            SaveAsDraft = true
        });

        // Simulate p2 getting assigned to another truck before confirmation
        p2.TruckId = "TRK-OTHER";
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<LoadPlanConflictException>(() => service.ConfirmAsync(draft.Id!.Value));

        // Neither p1 nor the plan status should have been mutated
        var reloadedPlan = await db.LoadingPlans.SingleAsync(lp => lp.Id == draft.Id);
        var reloadedP1 = await db.Parcels.SingleAsync(p => p.Id == p1.Id);
        Assert.Equal(LoadingPlanStatus.Draft, reloadedPlan.Status);
        Assert.Null(reloadedP1.TruckId);
    }

    [Fact]
    public async Task Delete_AllowsDraftAndBlocksConfirmedPlan()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db);
        var p1 = SeedParcel(db, "P-DEL");
        await db.SaveChangesAsync();

        var service = new LoadPlanService(db, new ExtremePointPackingService());
        var draft = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [p1.Id],
            SaveAsDraft = true
        });

        await service.DeleteAsync(draft.Id!.Value);
        Assert.Empty(await db.LoadingPlans.ToListAsync());

        var plan2 = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [p1.Id],
            SaveAsDraft = true
        });
        await service.ConfirmAsync(plan2.Id!.Value);

        await Assert.ThrowsAsync<LoadPlanConflictException>(() => service.DeleteAsync(plan2.Id!.Value));
    }

    [Fact]
    public async Task Generate_RejectsDeliveredParcels_AndKeepsManualAndVerifiedEligible()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "TRK-ELIG", lM: 3m, wM: 2m, hM: 2m, capKg: 200m);
        var manualParcel = SeedParcel(db, "P-MAN", mStatus: MeasurementStatus.MANUAL);
        var verifiedParcel = SeedParcel(db, "P-VER", mStatus: MeasurementStatus.VERIFIED);
        var deliveredParcel = SeedParcel(db, "P-DELIV", mStatus: MeasurementStatus.VERIFIED);
        deliveredParcel.Status = ParcelStatus.Delivered;
        await db.SaveChangesAsync();

        var service = new LoadPlanService(db, new ExtremePointPackingService());

        // Explicit Delivered parcel must be rejected
        await Assert.ThrowsAsync<LoadPlanValidationException>(() =>
            service.GenerateAsync(new GenerateLoadPlanRequest
            {
                TruckId = truck.Id,
                ParcelIds = [deliveredParcel.Id],
                SaveAsDraft = false
            }));

        // IncludeAllEligible must include MANUAL + VERIFIED and skip Delivered
        var plan = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            IncludeAllEligible = true,
            SaveAsDraft = false
        });

        Assert.Equal(2, plan.PlacedParcels.Count);
        Assert.Contains(plan.PlacedParcels, i => i.ParcelId == manualParcel.Id);
        Assert.Contains(plan.PlacedParcels, i => i.ParcelId == verifiedParcel.Id);
        Assert.DoesNotContain(plan.PlacedParcels, i => i.ParcelId == deliveredParcel.Id);
    }

    [Fact]
    public async Task LoadPlannerReady_ExcludesDeliveredAndConfirmedOrDispatchedPlanParcels()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "TRK-RDY", lM: 3m, wM: 2m, hM: 2m, capKg: 200m);
        var manualReady = SeedParcel(db, "P-MAN-RDY", mStatus: MeasurementStatus.MANUAL);
        var verifiedReady = SeedParcel(db, "P-VER-RDY", mStatus: MeasurementStatus.VERIFIED);
        var delivered = SeedParcel(db, "P-DELIV-RDY", mStatus: MeasurementStatus.VERIFIED);
        delivered.Status = ParcelStatus.Delivered;
        var inConfirmed = SeedParcel(db, "P-CONF-RDY", mStatus: MeasurementStatus.VERIFIED);
        var inDispatched = SeedParcel(db, "P-DISP-RDY", mStatus: MeasurementStatus.MANUAL);
        var inDraftOnly = SeedParcel(db, "P-DRAFT-RDY", mStatus: MeasurementStatus.VERIFIED);

        db.LoadingPlans.AddRange(
            new LoadingPlan
            {
                Id = Guid.NewGuid(),
                PlanCode = "LP-CONF-1",
                TruckId = truck.Id,
                Status = LoadingPlanStatus.Confirmed,
                Items = [new LoadingPlanItem { Id = Guid.NewGuid(), ParcelId = inConfirmed.Id, IsPlaced = true, LoadingSequence = 1 }]
            },
            new LoadingPlan
            {
                Id = Guid.NewGuid(),
                PlanCode = "LP-DISP-1",
                TruckId = truck.Id,
                Status = LoadingPlanStatus.Dispatched,
                Items = [new LoadingPlanItem { Id = Guid.NewGuid(), ParcelId = inDispatched.Id, IsPlaced = true, LoadingSequence = 1 }]
            },
            new LoadingPlan
            {
                Id = Guid.NewGuid(),
                PlanCode = "LP-DRAFT-1",
                TruckId = truck.Id,
                Status = LoadingPlanStatus.Draft,
                Items = [new LoadingPlanItem { Id = Guid.NewGuid(), ParcelId = inDraftOnly.Id, IsPlaced = true, LoadingSequence = 1 }]
            });
        await db.SaveChangesAsync();

        var dimensions = new ParcelDimensionService();
        Assert.True(dimensions.IsReadyForLoadPlanner(manualReady));
        Assert.True(dimensions.IsReadyForLoadPlanner(verifiedReady));
        Assert.False(dimensions.IsReadyForLoadPlanner(delivered));

        var registration = new ParcelRegistrationService(db, null!, dimensions, null!);
        var ready = await registration.GetLoadPlannerReadyParcelsAsync();

        var readyIds = ready.Select(p => p.Id).ToHashSet();
        Assert.Contains(manualReady.Id, readyIds);
        Assert.Contains(verifiedReady.Id, readyIds);
        Assert.Contains(inDraftOnly.Id, readyIds);
        Assert.DoesNotContain(delivered.Id, readyIds);
        Assert.DoesNotContain(inConfirmed.Id, readyIds);
        Assert.DoesNotContain(inDispatched.Id, readyIds);
    }
}
