using System.Text.Json;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Xunit;
using RouteEntity = CubeTwin.Api.Models.Route;

namespace CubeTwin.Api.Tests;

public class Batch1DataIntegrityRegressionTests
{
    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new CubeTwinDbContext(options);
    }

    private sealed class FailFirstSaveDbContext(DbContextOptions<CubeTwinDbContext> options) : CubeTwinDbContext(options)
    {
        private bool _failedOnce;

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (!_failedOnce)
            {
                _failedOnce = true;
                throw new DbUpdateException("Simulated database write failure.");
            }

            return base.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed class StubImageStorage : IImageStorageService
    {
        public Task<string> SaveImageAsync(Stream imageStream, string originalFileName, CancellationToken ct = default)
            => Task.FromResult("stub-image.png");
        public Task<Stream?> OpenReadAsync(string imageReference, CancellationToken ct = default)
            => Task.FromResult<Stream?>(new MemoryStream([0x89, 0x50, 0x4E, 0x47]));
        public bool Exists(string imageReference) => true;
        public Task DeleteAsync(string imageReference, CancellationToken ct = default) => Task.CompletedTask;
        public string GetContentType(string imageReference) => "image/png";
    }

    private sealed class StubDetectionService : IParcelDetectionService
    {
        public DetectionResultDto AnalyzeImage(byte[] imageBytes, ProcessParcelImageRequest? request = null)
            => new();

        public Task<DetectionResultDto> AnalyzeImageAsync(
            byte[] imageBytes, string fileName, ProcessParcelImageRequest? request = null, CancellationToken ct = default)
            => Task.FromResult(new DetectionResultDto());
    }

    private static Truck SeedTruck(CubeTwinDbContext db, string code, decimal capKg = 100m, TruckStatus status = TruckStatus.Available)
    {
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = code,
            RegistrationNumber = $"REG-{code}",
            TruckType = "Box Truck",
            Length = 4m,
            Width = 2m,
            Height = 2m,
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
        ParcelStatus status = ParcelStatus.Received,
        string? truckCode = null,
        MeasurementStatus mStatus = MeasurementStatus.MANUAL)
    {
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = tracking,
            Destination = "Chennai",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = weightKg,
            DeliverySequence = 1,
            Fragile = false,
            Status = status,
            TruckId = truckCode,
            RegistrationMethod = RegistrationMethod.MANUAL,
            MeasurementStatus = mStatus,
            CreatedAtUtc = DateTime.UtcNow.AddHours(-3),
            UpdatedAtUtc = DateTime.UtcNow.AddHours(-3)
        };
        db.Parcels.Add(parcel);
        return parcel;
    }

    private static ParcelRegistrationService CreateVisionService(CubeTwinDbContext db, IAlertService alerts) =>
        new(db, new StubImageStorage(), new ParcelDimensionService(), new StubDetectionService(), notifications: null, alerts: alerts);

    // 1. Delivered parcel cannot be reloaded through plan confirmation
    [Fact]
    public async Task LoadPlan_Confirm_RejectsDeliveredParcel_AndPreservesDeliveredStatus()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "TRK-DEL", capKg: 100m);
        var parcel = SeedParcel(db, "PKG-DEL-1", weightKg: 20m, status: ParcelStatus.Received);
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var loadPlans = new LoadPlanService(db, new ExtremePointPackingService(), notifications: null, alerts: alerts);

        var draft = await loadPlans.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [parcel.Id],
            SaveAsDraft = true
        });

        // Parcel gets delivered before the draft plan is confirmed.
        var tracked = await db.Parcels.FirstAsync(p => p.Id == parcel.Id);
        tracked.Status = ParcelStatus.Delivered;
        await db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<LoadPlanConflictException>(() => loadPlans.ConfirmAsync(draft.Id!.Value));
        Assert.Contains("Delivered", ex.Message);

        var reloadedParcel = await db.Parcels.AsNoTracking().FirstAsync(p => p.Id == parcel.Id);
        Assert.Equal(ParcelStatus.Delivered, reloadedParcel.Status);

        var reloadedPlan = await db.LoadingPlans.AsNoTracking().FirstAsync(lp => lp.Id == draft.Id);
        Assert.Equal(LoadingPlanStatus.Draft, reloadedPlan.Status);
    }

    // 2. Exception parcel is not overwritten when completing a stop
    [Fact]
    public async Task RouteStop_Complete_PreservesExceptionParcelAndAlert_WhileDeliveringEligibleParcel()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "TRK-EXC", capKg: 100m);
        var excParcel = SeedParcel(db, "PKG-EXC-1", weightKg: 10m, status: ParcelStatus.Loading, truckCode: truck.TruckCode);
        var okParcel = SeedParcel(db, "PKG-OK-1", weightKg: 15m, status: ParcelStatus.Loading, truckCode: truck.TruckCode);
        var route = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-EXC-1",
            RouteName = "Exception Test Route",
            TruckId = truck.Id,
            Status = RouteStatus.InProgress,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var stop = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            StopName = "Stop 1",
            Destination = "Chennai",
            SequenceNumber = 1,
            Status = RouteStopStatus.Arrived
        };
        db.Routes.Add(route);
        db.RouteStops.Add(stop);
        db.RouteStopParcels.AddRange(
            new RouteStopParcel { Id = Guid.NewGuid(), RouteStopId = stop.Id, ParcelId = excParcel.Id, AssignedAt = DateTimeOffset.UtcNow },
            new RouteStopParcel { Id = Guid.NewGuid(), RouteStopId = stop.Id, ParcelId = okParcel.Id, AssignedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var controller = new RoutesController(db, alerts);

        // Report delivery exception on excParcel
        var excResult = await controller.ReportDeliveryException(
            route.Id, stop.Id, excParcel.Id,
            new ReportDeliveryExceptionRequest { Reason = "Customer unavailable", ActorDisplayName = "Driver A" });
        Assert.IsType<CreatedResult>(excResult.Result);

        // Complete the stop
        var updateResult = await controller.UpdateStop(route.Id, stop.Id, new UpdateRouteStopRequest
        {
            StopName = stop.StopName,
            Destination = stop.Destination,
            SequenceNumber = 1,
            Status = RouteStopStatus.Completed
        });
        Assert.NotNull(updateResult.Value);

        var reloadedExc = await db.Parcels.AsNoTracking().FirstAsync(p => p.Id == excParcel.Id);
        var reloadedOk = await db.Parcels.AsNoTracking().FirstAsync(p => p.Id == okParcel.Id);
        Assert.Equal(ParcelStatus.Exception, reloadedExc.Status);
        Assert.Equal(ParcelStatus.Delivered, reloadedOk.Status);

        var activeAlert = await db.Alerts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.AlertType == AlertType.ParcelDeliveryException && a.ParcelId == excParcel.Id);
        Assert.NotNull(activeAlert);
        Assert.Equal(AlertStatus.New, activeAlert!.Status);
    }

    // 3. Vision weight update exceeding remaining capacity is rejected (409)
    [Fact]
    public async Task ConveyorVision_UpdateAndVerifyMeasurements_RejectsWeightExceedingCapacity()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "TRK-VCAP", capKg: 100m);
        SeedParcel(db, "PKG-OTHER", weightKg: 70m, status: ParcelStatus.Loading, truckCode: truck.TruckCode);
        var target = SeedParcel(db, "PKG-TARGET", weightKg: 20m, status: ParcelStatus.Loading, truckCode: truck.TruckCode, mStatus: MeasurementStatus.ESTIMATED);
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var service = CreateVisionService(db, alerts);
        var controller = new ConveyorVisionController(service, Options.Create(new ConveyorVisionOptions()));

        var updateRes = await controller.UpdateMeasurements(target.Id, new UpdateEstimatedDimensionsRequest
        {
            LengthM = 0.5m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 35m // 70 + 35 = 105 > 100
        }, CancellationToken.None);
        Assert.IsType<ConflictObjectResult>(updateRes.Result);

        var verifyRes = await controller.VerifyMeasurements(target.Id, new VerifyParcelMeasurementsRequest
        {
            LengthM = 0.5m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 35m,
            ConfirmVerification = true
        }, CancellationToken.None);
        Assert.IsType<ConflictObjectResult>(verifyRes.Result);

        var reloaded = await db.Parcels.AsNoTracking().FirstAsync(p => p.Id == target.Id);
        Assert.Equal(20m, reloaded.Weight);
        Assert.Equal(MeasurementStatus.ESTIMATED, reloaded.MeasurementStatus);
    }

    // 4. Successful vision weight update recalculates capacity alerts
    [Fact]
    public async Task ConveyorVision_WeightUpdateAndVerify_RecalculatesTruckCapacityAlerts()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "TRK-VSYNC", capKg: 100m);
        var parcel = SeedParcel(db, "PKG-VSYNC", weightKg: 50m, status: ParcelStatus.Loading, truckCode: truck.TruckCode, mStatus: MeasurementStatus.ESTIMATED);
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var service = CreateVisionService(db, alerts);

        // Update to 90 kg -> creates Medium TruckWeightCapacityNearLimit alert
        await service.UpdateMeasurementsAsync(parcel.Id, new UpdateEstimatedDimensionsRequest
        {
            LengthM = 0.5m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 90m
        });

        var capAlert = await db.Alerts.AsNoTracking()
            .SingleAsync(a => a.AlertType == AlertType.TruckWeightCapacityNearLimit && a.TruckId == truck.Id);
        Assert.Equal(AlertSeverity.Medium, capAlert.Severity);
        Assert.Equal(AlertStatus.New, capAlert.Status);

        // Verify at 96 kg -> upgrades same alert to High
        await service.VerifyMeasurementsAsync(parcel.Id, new VerifyParcelMeasurementsRequest
        {
            LengthM = 0.5m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 96m,
            ConfirmVerification = true
        });

        var upgraded = await db.Alerts.AsNoTracking().SingleAsync(a => a.Id == capAlert.Id);
        Assert.Equal(AlertSeverity.High, upgraded.Severity);
        Assert.Equal(1, upgraded.EscalationLevel);

        // Lower weight to 85 kg -> auto-resolves alert
        await service.UpdateMeasurementsAsync(parcel.Id, new UpdateEstimatedDimensionsRequest
        {
            LengthM = 0.5m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 85m
        });

        var resolved = await db.Alerts.AsNoTracking().SingleAsync(a => a.Id == capAlert.Id);
        Assert.Equal(AlertStatus.Resolved, resolved.Status);
    }

    // 5. Duplicate manual vision registration returns 409 Conflict
    [Fact]
    public async Task ConveyorVision_RegisterManual_DuplicateTrackingNumber_Returns409Conflict()
    {
        await using var db = CreateInMemoryDb();
        SeedParcel(db, "CV-DUP-001", weightKg: 10m);
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var service = CreateVisionService(db, alerts);
        var controller = new ConveyorVisionController(service, Options.Create(new ConveyorVisionOptions()));

        var result = await controller.RegisterManual(new ManualParcelRegistrationRequest
        {
            TrackingNumber = "cv-dup-001", // case-insensitive duplicate
            Name = "Duplicate Box",
            Category = "Standard Box",
            Destination = "Hub Intake",
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 5m
        }, CancellationToken.None);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        var problem = Assert.IsType<ProblemDetails>(conflict.Value);
        Assert.Equal("Duplicate tracking number", problem.Title);
    }

    // 6. Technical processing failure alert is created after transaction rollback & disposal
    [Fact]
    public async Task ParcelsController_Create_CreatesTechnicalFailureAlert_AfterDbUpdateExceptionRollback()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new FailFirstSaveDbContext(options);
        var alerts = new AlertService(db);
        var controller = new ParcelsController(db, notifications: null, alerts: alerts);

        await Assert.ThrowsAsync<DbUpdateException>(() => controller.Create(new CreateParcelRequest
        {
            TrackingNumber = "PKG-TECH-FAIL",
            Destination = "Mumbai",
            LengthM = 0.3m,
            WidthM = 0.2m,
            HeightM = 0.2m,
            WeightKg = 5m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Loading,
            TruckId = null
        }));

        var techAlert = await db.Alerts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.AlertType == AlertType.ParcelProcessingFailed);
        Assert.NotNull(techAlert);
        Assert.Equal(AlertCategory.System, techAlert!.Category);
        Assert.Equal(AlertStatus.New, techAlert.Status);
    }

    // 7. IncompleteParcelInformation resolves after truck assignment (Update + LoadPlan Confirm)
    [Fact]
    public async Task IncompleteParcelInformation_ResolvesAfterTruckAssignment_ViaUpdateAndLoadPlanConfirm()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "TRK-INC", capKg: 100m);
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var parcelsController = new ParcelsController(db, notifications: null, alerts: alerts);

        // Path A: Parcel created in Loading without truck -> raises IncompleteParcelInformation -> resolved via Update
        var createRes1 = await parcelsController.Create(new CreateParcelRequest
        {
            TrackingNumber = "PKG-INC-UPD",
            Destination = "Chennai",
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 10m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Loading,
            TruckId = null
        });
        var created1 = Assert.IsType<ParcelResponse>(Assert.IsType<CreatedAtActionResult>(createRes1.Result).Value);

        var alert1 = await db.Alerts.AsNoTracking()
            .SingleAsync(a => a.DedupeKey == $"IncompleteParcelInformation:{created1.Id:D}");
        Assert.Equal(AlertStatus.New, alert1.Status);

        var updateRes = await parcelsController.Update(created1.Id, new UpdateParcelRequest
        {
            TrackingNumber = "PKG-INC-UPD",
            Destination = "Chennai",
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 10m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Loading,
            TruckId = truck.TruckCode
        });
        Assert.NotNull(updateRes.Value);

        var resolved1 = await db.Alerts.AsNoTracking().SingleAsync(a => a.Id == alert1.Id);
        Assert.Equal(AlertStatus.Resolved, resolved1.Status);

        // Path B: Parcel created in Loading without truck -> resolved via LoadPlanService.ConfirmAsync
        var createRes2 = await parcelsController.Create(new CreateParcelRequest
        {
            TrackingNumber = "PKG-INC-LP",
            Destination = "Chennai",
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 12m,
            DeliverySequence = 2,
            Fragile = false,
            Status = ParcelStatus.Loading,
            TruckId = null
        });
        var created2 = Assert.IsType<ParcelResponse>(Assert.IsType<CreatedAtActionResult>(createRes2.Result).Value);

        var alert2 = await db.Alerts.AsNoTracking()
            .SingleAsync(a => a.DedupeKey == $"IncompleteParcelInformation:{created2.Id:D}");
        Assert.Equal(AlertStatus.New, alert2.Status);

        var loadPlans = new LoadPlanService(db, new ExtremePointPackingService(), notifications: null, alerts: alerts);
        var draft = await loadPlans.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [created2.Id],
            SaveAsDraft = true
        });
        await loadPlans.ConfirmAsync(draft.Id!.Value);

        var resolved2 = await db.Alerts.AsNoTracking().SingleAsync(a => a.Id == alert2.Id);
        Assert.Equal(AlertStatus.Resolved, resolved2.Status);
    }

    // 8. Maintenance trucks are rejected by parcel assignment and plan generation
    [Fact]
    public async Task MaintenanceTruck_RejectedByParcelAssignment_AndLoadPlanGeneration()
    {
        await using var db = CreateInMemoryDb();
        var maintTruck = SeedTruck(db, "TRK-MAINT", capKg: 100m, status: TruckStatus.Maintenance);
        var parcel = SeedParcel(db, "PKG-MAINT-1", weightKg: 10m, status: ParcelStatus.Received);
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var parcelsController = new ParcelsController(db, notifications: null, alerts: alerts);

        var createRes = await parcelsController.Create(new CreateParcelRequest
        {
            TrackingNumber = "PKG-MAINT-NEW",
            Destination = "Chennai",
            LengthM = 0.3m,
            WidthM = 0.2m,
            HeightM = 0.2m,
            WeightKg = 5m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Loading,
            TruckId = maintTruck.TruckCode
        });
        var conflict = Assert.IsType<ConflictObjectResult>(createRes.Result);
        var problem = Assert.IsType<ProblemDetails>(conflict.Value);
        Assert.Equal("Truck in maintenance", problem.Title);

        var loadPlans = new LoadPlanService(db, new ExtremePointPackingService(), notifications: null, alerts: alerts);
        var ex = await Assert.ThrowsAsync<LoadPlanConflictException>(() => loadPlans.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = maintTruck.Id,
            ParcelIds = [parcel.Id],
            SaveAsDraft = false
        }));
        Assert.Contains("Maintenance", ex.Message);
    }

    // 9. Delivered parcels are excluded from route capacity calculations and Control Tower conflict checks/snapshots
    [Fact]
    public async Task DeliveredParcels_ExcludedFromRouteCapacity_AndControlTowerChecksAndSnapshots()
    {
        await using var db = CreateInMemoryDb();
        var maintTruck = SeedTruck(db, "TRK-HIST-M", capKg: 100m, status: TruckStatus.Maintenance);
        var activeTruck = SeedTruck(db, "TRK-HIST-A", capKg: 100m, status: TruckStatus.Available);

        // Historical delivered parcel on Maintenance truck (120 kg > 100 kg capacity)
        var deliveredOnMaint = SeedParcel(db, "PKG-HIST-M", weightKg: 120m, status: ParcelStatus.Delivered, truckCode: maintTruck.TruckCode);
        // Historical delivered parcel with no truck (should not trigger UNASSIGNED_PARCEL)
        SeedParcel(db, "PKG-HIST-UNASS", weightKg: 10m, status: ParcelStatus.Delivered, truckCode: null);

        // Route on activeTruck carrying 80 kg Delivered + 30 kg Loading (= 110 kg total, but only 30 kg active <= 100 kg)
        var deliveredOnRoute = SeedParcel(db, "PKG-RT-DEL", weightKg: 80m, status: ParcelStatus.Delivered, truckCode: activeTruck.TruckCode);
        var activeOnRoute = SeedParcel(db, "PKG-RT-ACT", weightKg: 30m, status: ParcelStatus.Loading, truckCode: activeTruck.TruckCode);
        var route = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-HIST-1",
            RouteName = "Historical Delivered Weight Test",
            TruckId = activeTruck.Id,
            Status = RouteStatus.InProgress,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var stop1 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            StopName = "Completed Stop",
            Destination = "Chennai",
            SequenceNumber = 1,
            Status = RouteStopStatus.Completed
        };
        var stop2 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            StopName = "Pending Stop",
            Destination = "Madurai",
            SequenceNumber = 2,
            Status = RouteStopStatus.Pending
        };
        db.Routes.Add(route);
        db.RouteStops.AddRange(stop1, stop2);
        db.RouteStopParcels.AddRange(
            new RouteStopParcel { Id = Guid.NewGuid(), RouteStopId = stop1.Id, ParcelId = deliveredOnRoute.Id, AssignedAt = DateTimeOffset.UtcNow },
            new RouteStopParcel { Id = Guid.NewGuid(), RouteStopId = stop2.Id, ParcelId = activeOnRoute.Id, AssignedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        // A. Route Update should succeed because active route weight is 30 kg (<= 100 kg), ignoring 80 kg Delivered
        var alerts = new AlertService(db);
        var routesController = new RoutesController(db, alerts);
        var routeUpdate = await routesController.Update(route.Id, new UpdateRouteRequest
        {
            RouteCode = route.RouteCode,
            RouteName = "Updated Name",
            TruckId = activeTruck.Id,
            Status = RouteStatus.InProgress
        });
        Assert.NotNull(routeUpdate.Value);
        Assert.Equal("Updated Name", routeUpdate.Value!.RouteName);

        // B. Control Tower analyzer must NOT raise TRUCK_MAINTENANCE_CONFLICT or UNASSIGNED_PARCEL for Delivered parcels
        var analyzer = new ControlTowerAnalyzerService(
            db,
            Options.Create(new ControlTowerOptions()),
            new ControlTowerExplanationService());
        var analysis = await analyzer.AnalyzeAsync();
        Assert.DoesNotContain(analysis.Exceptions, e =>
            e.RuleCode == ControlTowerAnalyzerService.RuleCodes.TruckMaintenanceConflict &&
            e.EntityId == maintTruck.Id);
        Assert.DoesNotContain(analysis.Exceptions, e =>
            e.RuleCode == ControlTowerAnalyzerService.RuleCodes.UnassignedParcel);

        // C. Control Tower BuildEntitySnapshot must exclude Delivered parcels for Truck snapshots
        var contextBuilder = new ControlTowerContextBuilder();
        var snapshot = new ControlTowerOperationalSnapshot(
            await db.Parcels.AsNoTracking().ToListAsync(),
            await db.Trucks.AsNoTracking().ToListAsync(),
            await db.LoadingPlans.AsNoTracking().ToListAsync());
        var truckException = new ControlTowerExceptionDto
        {
            Id = "test",
            RuleCode = ControlTowerAnalyzerService.RuleCodes.TruckCapacityRisk,
            EntityType = "Truck",
            EntityId = activeTruck.Id,
            EntityDisplayName = activeTruck.TruckCode
        };
        var entityJson = contextBuilder.BuildSingleExceptionContext(truckException, analysis, snapshot);
        using var doc = JsonDocument.Parse(entityJson);
        var entityObj = doc.RootElement.GetProperty("entityDetails");
        Assert.Equal(1, entityObj.GetProperty("assignedParcelCount").GetInt32());
        Assert.Equal(30m, entityObj.GetProperty("assignedWeightKg").GetDecimal());
    }
}
