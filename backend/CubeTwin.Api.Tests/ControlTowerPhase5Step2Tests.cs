using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;
using RouteEntity = CubeTwin.Api.Models.Route;

namespace CubeTwin.Api.Tests;

public class ControlTowerPhase5Step2Tests
{
    private static CubeTwinDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static Truck SeedTruck(CubeTwinDbContext db, string code = "TRK-S2")
    {
        var t = new Truck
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
        db.Trucks.Add(t);
        return t;
    }

    private static Parcel SeedParcel(CubeTwinDbContext db, string tracking, string? truckCode, ParcelStatus status = ParcelStatus.Received)
    {
        var p = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = tracking,
            Destination = "Hub",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 10m,
            DeliverySequence = 1,
            TruckId = truckCode,
            Status = status,
            MeasurementStatus = MeasurementStatus.VERIFIED,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.Parcels.Add(p);
        return p;
    }

    [Fact]
    public async Task ActiveRouteWithUnplacedParcels_FlagsOpenStopUnplaced_ExcludesCompletedStopParcels()
    {
        using var db = CreateDb();
        var truck = SeedTruck(db, "TRK-R1");
        var completedParcel = SeedParcel(db, "PKG-COMP", truck.TruckCode, ParcelStatus.Received);
        var unplacedParcel = SeedParcel(db, "PKG-UNPL", truck.TruckCode, ParcelStatus.Received);

        var route = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-UNPL-1",
            RouteName = "Unplaced Test",
            TruckId = truck.Id,
            Status = RouteStatus.InProgress,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var stop1 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            SequenceNumber = 1,
            StopName = "Done Stop",
            Destination = "City A",
            Status = RouteStopStatus.Completed
        };
        var stop2 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            SequenceNumber = 2,
            StopName = "Open Stop",
            Destination = "City B",
            Status = RouteStopStatus.Pending
        };
        db.Routes.Add(route);
        db.RouteStops.AddRange(stop1, stop2);
        db.RouteStopParcels.AddRange(
            new RouteStopParcel { Id = Guid.NewGuid(), RouteStopId = stop1.Id, ParcelId = completedParcel.Id, AssignedAt = DateTimeOffset.UtcNow },
            new RouteStopParcel { Id = Guid.NewGuid(), RouteStopId = stop2.Id, ParcelId = unplacedParcel.Id, AssignedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var analyzer = new ControlTowerAnalyzerService(db, Options.Create(new ControlTowerOptions()));
        var result = await analyzer.AnalyzeAsync();

        var ex = Assert.Single(result.Exceptions, e => e.RuleCode == ControlTowerAnalyzerService.RuleCodes.ActiveRouteWithUnplacedParcels);
        Assert.Equal(ControlTowerSeverity.High, ex.Severity);
        Assert.Contains("PKG-UNPL", ex.RootCause);
        Assert.DoesNotContain("PKG-COMP", ex.RootCause);
        Assert.NotEmpty(ex.RecommendedActions);
    }

    [Fact]
    public async Task RouteLoadingPlanMismatch_DetectsTruckMismatch_IgnoresDraftPlans()
    {
        using var db = CreateDb();
        var truck1 = SeedTruck(db, "TRK-M1");
        var truck2 = SeedTruck(db, "TRK-M2");
        var parcel = SeedParcel(db, "PKG-M1", truck1.TruckCode);

        var route = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-MISMATCH",
            RouteName = "Mismatch Route",
            TruckId = truck1.Id,
            Status = RouteStatus.Planned,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var stop1 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            SequenceNumber = 1,
            StopName = "Stop 1",
            Destination = "City A",
            Status = RouteStopStatus.Pending
        };
        db.Routes.Add(route);
        db.RouteStops.Add(stop1);
        db.RouteStopParcels.Add(new RouteStopParcel { Id = Guid.NewGuid(), RouteStopId = stop1.Id, ParcelId = parcel.Id, AssignedAt = DateTimeOffset.UtcNow });

        // Confirmed plan linked to routeId but targeting truck2 -> Critical mismatch
        db.LoadingPlans.Add(new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-CONF-MISMATCH",
            TruckId = truck2.Id,
            RouteId = route.Id,
            Status = LoadingPlanStatus.Confirmed,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
            Items = [new LoadingPlanItem { Id = Guid.NewGuid(), ParcelId = parcel.Id, IsPlaced = true }]
        });

        // Draft plan targeting truck2 should be ignored
        db.LoadingPlans.Add(new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-DRAFT-IGNORE",
            TruckId = truck2.Id,
            RouteId = route.Id,
            Status = LoadingPlanStatus.Draft,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var analyzer = new ControlTowerAnalyzerService(db, Options.Create(new ControlTowerOptions()));
        var result = await analyzer.AnalyzeAsync();

        var ex = Assert.Single(result.Exceptions, e => e.RuleCode == ControlTowerAnalyzerService.RuleCodes.RouteLoadingPlanMismatch);
        Assert.Equal(ControlTowerSeverity.Critical, ex.Severity);
        Assert.Contains("LP-CONF-MISMATCH", ex.RootCause);
        Assert.DoesNotContain("LP-DRAFT-IGNORE", ex.RootCause);
    }

    [Fact]
    public async Task RouteStopSequenceBlock_DetectsOutOfSequence_AllowsValidCompletedOrSkipped()
    {
        using var db = CreateDb();
        var truck = SeedTruck(db, "TRK-SEQ");

        var blockedRoute = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-BLOCKED",
            RouteName = "Blocked Sequence",
            TruckId = truck.Id,
            Status = RouteStatus.InProgress,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Routes.Add(blockedRoute);
        db.RouteStops.AddRange(
            new RouteStop { Id = Guid.NewGuid(), RouteId = blockedRoute.Id, SequenceNumber = 1, StopName = "S1", Destination = "D1", Status = RouteStopStatus.Pending },
            new RouteStop { Id = Guid.NewGuid(), RouteId = blockedRoute.Id, SequenceNumber = 2, StopName = "S2", Destination = "D2", Status = RouteStopStatus.Completed });

        var validRoute = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-VALID",
            RouteName = "Valid Skipped Sequence",
            TruckId = truck.Id,
            Status = RouteStatus.InProgress,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Routes.Add(validRoute);
        db.RouteStops.AddRange(
            new RouteStop { Id = Guid.NewGuid(), RouteId = validRoute.Id, SequenceNumber = 1, StopName = "V1", Destination = "D1", Status = RouteStopStatus.Skipped },
            new RouteStop { Id = Guid.NewGuid(), RouteId = validRoute.Id, SequenceNumber = 2, StopName = "V2", Destination = "D2", Status = RouteStopStatus.Completed },
            new RouteStop { Id = Guid.NewGuid(), RouteId = validRoute.Id, SequenceNumber = 3, StopName = "V3", Destination = "D3", Status = RouteStopStatus.Pending });
        await db.SaveChangesAsync();

        var analyzer = new ControlTowerAnalyzerService(db, Options.Create(new ControlTowerOptions()));
        var result = await analyzer.AnalyzeAsync();

        var seqExceptions = result.Exceptions.Where(e => e.RuleCode == ControlTowerAnalyzerService.RuleCodes.RouteStopSequenceBlock).ToList();
        var ex = Assert.Single(seqExceptions);
        Assert.Equal(blockedRoute.Id, ex.EntityId);
        Assert.Equal(ControlTowerSeverity.High, ex.Severity);
    }

    [Fact]
    public async Task RouteExecutionRisk_DetectsCompletedRouteWithOpenStop_AndInProgressWithAllFinished()
    {
        using var db = CreateDb();
        var truck = SeedTruck(db, "TRK-EXEC");

        var completedBad = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-COMP-BAD",
            RouteName = "Completed Bad",
            TruckId = truck.Id,
            Status = RouteStatus.Completed,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var inProgressDone = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-INPROG-DONE",
            RouteName = "InProgress Done",
            TruckId = truck.Id,
            Status = RouteStatus.InProgress,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Routes.AddRange(completedBad, inProgressDone);
        db.RouteStops.AddRange(
            new RouteStop { Id = Guid.NewGuid(), RouteId = completedBad.Id, SequenceNumber = 1, StopName = "Open", Destination = "D1", Status = RouteStopStatus.Pending },
            new RouteStop { Id = Guid.NewGuid(), RouteId = inProgressDone.Id, SequenceNumber = 1, StopName = "Done", Destination = "D2", Status = RouteStopStatus.Completed });
        await db.SaveChangesAsync();

        var analyzer = new ControlTowerAnalyzerService(db, Options.Create(new ControlTowerOptions()));
        var result = await analyzer.AnalyzeAsync();

        var execExceptions = result.Exceptions.Where(e => e.RuleCode == ControlTowerAnalyzerService.RuleCodes.RouteExecutionRisk).ToList();
        Assert.Equal(2, execExceptions.Count);
        Assert.Contains(execExceptions, e => e.EntityId == completedBad.Id && e.Severity == ControlTowerSeverity.High);
        Assert.Contains(execExceptions, e => e.EntityId == inProgressDone.Id && e.Severity == ControlTowerSeverity.High);
    }

    [Fact]
    public async Task AlertCorrelation_CorrelatesDuplicateEntityAlert_AndEmitsStandaloneAlertWithoutMutatingDb()
    {
        using var db = CreateDb();
        var parcel = SeedParcel(db, "PKG-EX-ALERT", null, ParcelStatus.Exception);

        var correlatedAlert = new Alert
        {
            Id = Guid.NewGuid(),
            AlertCode = "ALT-CORR-1",
            Category = AlertCategory.Parcel,
            AlertType = AlertType.ParcelDeliveryException,
            Severity = AlertSeverity.High,
            Status = AlertStatus.Acknowledged,
            Title = "Parcel exception alert",
            Message = "Delivery exception triggered",
            ParcelId = parcel.Id,
            ParcelTrackingNumberSnapshot = parcel.TrackingNumber,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var standaloneAlert = new Alert
        {
            Id = Guid.NewGuid(),
            AlertCode = "ALT-STANDALONE-1",
            Category = AlertCategory.Route,
            AlertType = AlertType.RouteCancelledAfterDispatch,
            Severity = AlertSeverity.Critical,
            Status = AlertStatus.New,
            Title = "Route cancelled after dispatch",
            Message = "Route RT-999 was cancelled after dispatch.",
            RouteCodeSnapshot = "RT-999",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Alerts.AddRange(correlatedAlert, standaloneAlert);
        await db.SaveChangesAsync();

        var analyzer = new ControlTowerAnalyzerService(db, Options.Create(new ControlTowerOptions()));
        var result = await analyzer.AnalyzeAsync();

        var parcelEx = Assert.Single(result.Exceptions, e => e.RuleCode == ControlTowerAnalyzerService.RuleCodes.ParcelException);
        Assert.Contains("ALT-CORR-1", parcelEx.RootCause);

        // No duplicate ACTIVE_OPERATIONAL_ALERT for correlatedAlert
        Assert.DoesNotContain(result.Exceptions, e => e.RuleCode == ControlTowerAnalyzerService.RuleCodes.ActiveOperationalAlert && e.EntityId == correlatedAlert.Id);

        // Standalone alert emitted with mapped severity & entity context
        var standaloneEx = Assert.Single(result.Exceptions, e => e.RuleCode == ControlTowerAnalyzerService.RuleCodes.ActiveOperationalAlert && e.EntityId == standaloneAlert.Id);
        Assert.Equal(ControlTowerSeverity.Critical, standaloneEx.Severity);
        Assert.Contains("RT-999", standaloneEx.Summary);
        Assert.Contains("New", standaloneEx.Summary);

        // Alerts in DB remain untouched
        Assert.Equal(AlertStatus.Acknowledged, (await db.Alerts.AsNoTracking().SingleAsync(a => a.Id == correlatedAlert.Id)).Status);
        Assert.Equal(AlertStatus.New, (await db.Alerts.AsNoTracking().SingleAsync(a => a.Id == standaloneAlert.Id)).Status);
    }
}
