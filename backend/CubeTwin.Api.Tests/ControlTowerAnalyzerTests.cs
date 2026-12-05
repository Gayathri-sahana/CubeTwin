using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace CubeTwin.Api.Tests;

public class ControlTowerAnalyzerTests
{
    private static readonly DateTime FixedNowUtc = new(2026, 12, 4, 14, 0, 0, DateTimeKind.Utc);

    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static ControlTowerAnalyzerService CreateService(
        CubeTwinDbContext db,
        ControlTowerOptions? opts = null)
        => new(db, Options.Create(opts ?? new ControlTowerOptions()));

    [Fact]
    public async Task AnalyzeAsync_EmptyDatabase_ReturnsZeroExceptionsAndCounts()
    {
        await using var db = CreateInMemoryDb();
        var service = CreateService(db);

        var result = await service.AnalyzeAsync(FixedNowUtc);

        Assert.Empty(result.Exceptions);
        Assert.Equal(0, result.Summary.TotalExceptions);
        Assert.Equal(0, result.Summary.CriticalCount);
        Assert.Equal(0, result.Summary.HighCount);
        Assert.Equal(0, result.Summary.WarningCount);
        Assert.Equal(0, result.Summary.AffectedParcelCount);
        Assert.Equal(0, result.Summary.AffectedTruckCount);
        Assert.Equal(0, result.Summary.AffectedLoadingPlanCount);
        Assert.Equal(FixedNowUtc, result.Summary.AnalyzedAtUtc);
    }

    [Fact]
    public async Task AnalyzeAsync_ParcelException_FlagsCritical()
    {
        await using var db = CreateInMemoryDb();
        db.Parcels.Add(new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "EX-100",
            Destination = "Mumbai",
            Length = 0.30m,
            Width = 0.20m,
            Height = 0.15m,
            Weight = 5m,
            Status = ParcelStatus.Exception,
            MeasurementStatus = MeasurementStatus.MANUAL,
            TruckId = "TRK-1",
            CreatedAtUtc = FixedNowUtc.AddMinutes(-5),
            UpdatedAtUtc = FixedNowUtc.AddMinutes(-5)
        });
        await db.SaveChangesAsync();

        var result = await CreateService(db).AnalyzeAsync(FixedNowUtc);

        var ex = Assert.Single(result.Exceptions);
        Assert.Equal(ControlTowerAnalyzerService.RuleCodes.ParcelException, ex.RuleCode);
        Assert.Equal(ControlTowerSeverity.Critical, ex.Severity);
        Assert.Equal("Parcel", ex.EntityType);
        Assert.Equal("EX-100", ex.EntityDisplayName);
        Assert.Equal(1, result.Summary.CriticalCount);
        Assert.Equal(1, result.Summary.AffectedParcelCount);
    }

    [Fact]
    public async Task AnalyzeAsync_MeasurementPending_RespectsThresholdAndExplainsUpdatedAtLimitation()
    {
        await using var db = CreateInMemoryDb();
        db.Parcels.AddRange(
            new Parcel
            {
                Id = Guid.NewGuid(),
                TrackingNumber = "PEND-OLD",
                Destination = "Hub",
                Status = ParcelStatus.Received,
                MeasurementStatus = MeasurementStatus.PENDING,
                CreatedAtUtc = FixedNowUtc.AddHours(-2),
                UpdatedAtUtc = FixedNowUtc.AddMinutes(-45) // > 30m threshold
            },
            new Parcel
            {
                Id = Guid.NewGuid(),
                TrackingNumber = "EST-OLD",
                Destination = "Hub",
                Status = ParcelStatus.Received,
                MeasurementStatus = MeasurementStatus.ESTIMATED,
                CreatedAtUtc = FixedNowUtc.AddHours(-2),
                UpdatedAtUtc = FixedNowUtc.AddMinutes(-31) // > 30m threshold
            },
            new Parcel
            {
                Id = Guid.NewGuid(),
                TrackingNumber = "PEND-FRESH",
                Destination = "Hub",
                Status = ParcelStatus.Received,
                MeasurementStatus = MeasurementStatus.PENDING,
                CreatedAtUtc = FixedNowUtc.AddMinutes(-10),
                UpdatedAtUtc = FixedNowUtc.AddMinutes(-10) // <= 30m threshold
            });
        await db.SaveChangesAsync();

        var result = await CreateService(db).AnalyzeAsync(FixedNowUtc);

        Assert.Equal(2, result.Exceptions.Count);
        Assert.All(result.Exceptions, e =>
        {
            Assert.Equal(ControlTowerAnalyzerService.RuleCodes.MeasurementPending, e.RuleCode);
            Assert.Equal(ControlTowerSeverity.Warning, e.Severity);
            Assert.Contains("UpdatedAtUtc", e.RootCause);
        });
        Assert.DoesNotContain(result.Exceptions, e => e.EntityDisplayName == "PEND-FRESH");
    }

    [Fact]
    public async Task AnalyzeAsync_UnassignedParcel_UsesCreatedAtThreshold()
    {
        await using var db = CreateInMemoryDb();
        db.Parcels.AddRange(
            new Parcel
            {
                Id = Guid.NewGuid(),
                TrackingNumber = "UNASS-OLD",
                Destination = "Delhi",
                Length = 0.4m,
                Width = 0.3m,
                Height = 0.2m,
                Weight = 10m,
                Status = ParcelStatus.Received,
                MeasurementStatus = MeasurementStatus.VERIFIED,
                TruckId = null,
                CreatedAtUtc = FixedNowUtc.AddMinutes(-90), // > 60m
                UpdatedAtUtc = FixedNowUtc.AddMinutes(-5)
            },
            new Parcel
            {
                Id = Guid.NewGuid(),
                TrackingNumber = "UNASS-FRESH",
                Destination = "Delhi",
                Length = 0.4m,
                Width = 0.3m,
                Height = 0.2m,
                Weight = 10m,
                Status = ParcelStatus.Received,
                MeasurementStatus = MeasurementStatus.MANUAL,
                TruckId = null,
                CreatedAtUtc = FixedNowUtc.AddMinutes(-30), // <= 60m
                UpdatedAtUtc = FixedNowUtc.AddMinutes(-5)
            });
        await db.SaveChangesAsync();

        var result = await CreateService(db).AnalyzeAsync(FixedNowUtc);

        var ex = Assert.Single(result.Exceptions);
        Assert.Equal(ControlTowerAnalyzerService.RuleCodes.UnassignedParcel, ex.RuleCode);
        Assert.Equal(ControlTowerSeverity.Warning, ex.Severity);
        Assert.Equal("UNASS-OLD", ex.EntityDisplayName);
    }

    [Fact]
    public async Task AnalyzeAsync_UnplacedParcels_FlagsHighAndIncludesReasons()
    {
        await using var db = CreateInMemoryDb();
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-U1",
            RegistrationNumber = "MH-01-U1",
            TruckType = "Box Truck",
            Length = 5m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 100m,
            Status = TruckStatus.Available
        };
        var plan = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-UNP-1",
            TruckId = truck.Id,
            Status = LoadingPlanStatus.Draft,
            ParcelCount = 1,
            UnplacedCount = 2,
            CreatedAtUtc = FixedNowUtc.AddMinutes(-10),
            UpdatedAtUtc = FixedNowUtc.AddMinutes(-10),
            Items =
            [
                new LoadingPlanItem
                {
                    Id = Guid.NewGuid(),
                    ParcelId = Guid.NewGuid(),
                    IsPlaced = false,
                    UnplacedReason = "ExceedsWeightCapacity"
                },
                new LoadingPlanItem
                {
                    Id = Guid.NewGuid(),
                    ParcelId = Guid.NewGuid(),
                    IsPlaced = false,
                    UnplacedReason = "DoesNotFit"
                }
            ]
        };
        db.Trucks.Add(truck);
        db.LoadingPlans.Add(plan);
        await db.SaveChangesAsync();

        var result = await CreateService(db).AnalyzeAsync(FixedNowUtc);

        var ex = Assert.Single(result.Exceptions);
        Assert.Equal(ControlTowerAnalyzerService.RuleCodes.UnplacedParcels, ex.RuleCode);
        Assert.Equal(ControlTowerSeverity.High, ex.Severity);
        Assert.Contains("ExceedsWeightCapacity", ex.RootCause);
        Assert.Contains("DoesNotFit", ex.RootCause);
    }

    [Fact]
    public async Task AnalyzeAsync_TruckCapacityRisk_DistinguishesCriticalAndWarningWithoutDuplicates()
    {
        await using var db = CreateInMemoryDb();
        var overTruck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-OVER",
            RegistrationNumber = "MH-01-OV",
            TruckType = "Box Truck",
            Length = 7m,
            Width = 2.5m,
            Height = 2.8m,
            MaxWeightCapacity = 100m,
            Status = TruckStatus.Available
        };
        var highTruck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-HIGH",
            RegistrationNumber = "MH-01-HI",
            TruckType = "Box Truck",
            Length = 7m,
            Width = 2.5m,
            Height = 2.8m,
            MaxWeightCapacity = 100m,
            Status = TruckStatus.Available
        };

        db.Trucks.AddRange(overTruck, highTruck);
        db.Parcels.AddRange(
            new Parcel
            {
                Id = Guid.NewGuid(),
                TrackingNumber = "OV-P1",
                Destination = "A",
                Weight = 110m, // 110% over capacity
                Status = ParcelStatus.Loading,
                MeasurementStatus = MeasurementStatus.VERIFIED,
                TruckId = "TRK-OVER",
                CreatedAtUtc = FixedNowUtc.AddMinutes(-5),
                UpdatedAtUtc = FixedNowUtc.AddMinutes(-5)
            },
            new Parcel
            {
                Id = Guid.NewGuid(),
                TrackingNumber = "HI-P1",
                Destination = "B",
                Weight = 92m, // 92% >= 90%
                Status = ParcelStatus.Loading,
                MeasurementStatus = MeasurementStatus.VERIFIED,
                TruckId = "TRK-HIGH",
                CreatedAtUtc = FixedNowUtc.AddMinutes(-5),
                UpdatedAtUtc = FixedNowUtc.AddMinutes(-5)
            });

        // Also add an active plan with >=90% volume on highTruck to verify no duplicate TruckCapacityRisk alert
        db.LoadingPlans.Add(new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-HIGH",
            TruckId = highTruck.Id,
            Status = LoadingPlanStatus.Confirmed,
            WeightUtilizationPct = 92m,
            VolumeUtilizationPct = 95m,
            CreatedAtUtc = FixedNowUtc.AddMinutes(-5),
            UpdatedAtUtc = FixedNowUtc.AddMinutes(-5)
        });
        await db.SaveChangesAsync();

        var result = await CreateService(db).AnalyzeAsync(FixedNowUtc);

        var capAlerts = result.Exceptions
            .Where(e => e.RuleCode == ControlTowerAnalyzerService.RuleCodes.TruckCapacityRisk)
            .ToList();
        Assert.Equal(2, capAlerts.Count);

        var overAlert = Assert.Single(capAlerts, a => a.EntityId == overTruck.Id);
        Assert.Equal(ControlTowerSeverity.Critical, overAlert.Severity);

        var highAlert = Assert.Single(capAlerts, a => a.EntityId == highTruck.Id);
        Assert.Equal(ControlTowerSeverity.Warning, highAlert.Severity);
    }

    [Fact]
    public async Task AnalyzeAsync_TruckMaintenanceConflict_FlagsHigh()
    {
        await using var db = CreateInMemoryDb();
        var maintTruck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-MNT",
            RegistrationNumber = "MH-01-MN",
            TruckType = "Van",
            Length = 4m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 500m,
            Status = TruckStatus.Maintenance
        };
        db.Trucks.Add(maintTruck);
        db.Parcels.Add(new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "MNT-P1",
            Destination = "Pune",
            Weight = 10m,
            Status = ParcelStatus.Loading,
            MeasurementStatus = MeasurementStatus.MANUAL,
            TruckId = "TRK-MNT",
            CreatedAtUtc = FixedNowUtc.AddMinutes(-5),
            UpdatedAtUtc = FixedNowUtc.AddMinutes(-5)
        });
        await db.SaveChangesAsync();

        var result = await CreateService(db).AnalyzeAsync(FixedNowUtc);

        var ex = Assert.Single(result.Exceptions);
        Assert.Equal(ControlTowerAnalyzerService.RuleCodes.TruckMaintenanceConflict, ex.RuleCode);
        Assert.Equal(ControlTowerSeverity.High, ex.Severity);
        Assert.Equal(maintTruck.Id, ex.EntityId);
    }

    [Fact]
    public async Task AnalyzeAsync_StaleLoadingPlans_RespectsThresholdAndIgnoresDispatched()
    {
        await using var db = CreateInMemoryDb();
        var truckId = Guid.NewGuid();
        db.Trucks.Add(new Truck
        {
            Id = truckId,
            TruckCode = "TRK-ST",
            RegistrationNumber = "MH-01-ST",
            TruckType = "Box Truck",
            Length = 6m,
            Width = 2.2m,
            Height = 2.4m,
            MaxWeightCapacity = 1000m,
            Status = TruckStatus.Available
        });
        db.LoadingPlans.AddRange(
            new LoadingPlan
            {
                Id = Guid.NewGuid(),
                PlanCode = "LP-STALE-DRAFT",
                TruckId = truckId,
                Status = LoadingPlanStatus.Draft,
                CreatedAtUtc = FixedNowUtc.AddHours(-5),
                UpdatedAtUtc = FixedNowUtc.AddHours(-3) // > 2h
            },
            new LoadingPlan
            {
                Id = Guid.NewGuid(),
                PlanCode = "LP-DISPATCHED-OLD",
                TruckId = truckId,
                Status = LoadingPlanStatus.Dispatched,
                CreatedAtUtc = FixedNowUtc.AddHours(-10),
                UpdatedAtUtc = FixedNowUtc.AddHours(-8) // ignored
            });
        await db.SaveChangesAsync();

        var result = await CreateService(db).AnalyzeAsync(FixedNowUtc);

        var ex = Assert.Single(result.Exceptions);
        Assert.Equal(ControlTowerAnalyzerService.RuleCodes.StaleLoadingPlan, ex.RuleCode);
        Assert.Equal(ControlTowerSeverity.Warning, ex.Severity);
        Assert.Equal("LP-STALE-DRAFT", ex.EntityDisplayName);
        Assert.Contains("UpdatedAtUtc", ex.RootCause);
    }

    [Fact]
    public async Task AnalyzeAsync_MultipleSimultaneousExceptionsAndNullRelationships_CountsDistinctAffectedEntities()
    {
        await using var db = CreateInMemoryDb();

        // Single parcel triggering BOTH PARCEL_EXCEPTION (Critical) and UNASSIGNED_PARCEL (Warning)
        var multiParcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "MULTI-P1",
            Destination = "Chennai",
            Weight = 5m,
            Status = ParcelStatus.Exception,
            MeasurementStatus = MeasurementStatus.VERIFIED,
            TruckId = null,
            CreatedAtUtc = FixedNowUtc.AddHours(-3),
            UpdatedAtUtc = FixedNowUtc.AddHours(-1)
        };
        db.Parcels.Add(multiParcel);

        // Loading plan with missing Truck navigation and empty Items
        var orphanPlan = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-ORPHAN",
            TruckId = Guid.NewGuid(),
            Truck = null,
            Status = LoadingPlanStatus.Confirmed,
            UnplacedCount = 1,
            CreatedAtUtc = FixedNowUtc.AddHours(-4),
            UpdatedAtUtc = FixedNowUtc.AddHours(-4),
            Items = []
        };
        db.LoadingPlans.Add(orphanPlan);
        await db.SaveChangesAsync();

        var result = await CreateService(db).AnalyzeAsync(FixedNowUtc);

        // multiParcel: 2 exceptions; orphanPlan: 2 exceptions (UNPLACED_PARCELS + STALE_LOADING_PLAN)
        Assert.Equal(4, result.Summary.TotalExceptions);
        Assert.Equal(1, result.Summary.CriticalCount);
        Assert.Equal(1, result.Summary.HighCount);
        Assert.Equal(2, result.Summary.WarningCount);
        // Distinct entity counts must NOT double-count the same entity
        Assert.Equal(1, result.Summary.AffectedParcelCount);
        Assert.Equal(0, result.Summary.AffectedTruckCount);
        Assert.Equal(1, result.Summary.AffectedLoadingPlanCount);
    }
}
