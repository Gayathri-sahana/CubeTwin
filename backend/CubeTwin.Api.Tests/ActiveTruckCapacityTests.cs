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

namespace CubeTwin.Api.Tests;

public class ActiveTruckCapacityTests
{
    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static Truck SeedTruck(CubeTwinDbContext db, string code = "IT1-8123", decimal capKg = 100m, TruckStatus status = TruckStatus.Available)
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
        ParcelStatus status,
        string? truckCode,
        int seq = 1)
    {
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = tracking,
            Destination = "Mumbai",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = weightKg,
            DeliverySequence = seq,
            Fragile = false,
            Status = status,
            TruckId = truckCode,
            RegistrationMethod = RegistrationMethod.MANUAL,
            MeasurementStatus = MeasurementStatus.MANUAL
        };
        db.Parcels.Add(parcel);
        return parcel;
    }

    [Fact]
    public async Task TrucksController_ExcludesDeliveredParcelsFromActiveCountAndWeight()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "IT1-8123", capKg: 100m);
        SeedParcel(db, "ITP1-8123", weightKg: 10m, status: ParcelStatus.Delivered, truckCode: truck.TruckCode, seq: 1);
        SeedParcel(db, "CV-20261204-1427", weightKg: 34m, status: ParcelStatus.Loading, truckCode: truck.TruckCode, seq: 2);
        await db.SaveChangesAsync();

        var controller = new TrucksController(db);
        var result = await controller.GetById(truck.Id);
        var response = Assert.IsType<TruckResponse>(result.Value);

        Assert.Equal(1, response.ParcelCount);
        Assert.Equal(34m, response.AssignedWeight);
        Assert.Equal(66m, response.RemainingWeight);
        Assert.Equal(TruckStatus.Available, response.Status);
    }

    [Fact]
    public async Task TrucksController_CapacityReductionUsesActiveWeight_WhileDeleteAndRenameStayProtected()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "IT1-8123", capKg: 100m);
        SeedParcel(db, "ITP1-8123", weightKg: 10m, status: ParcelStatus.Delivered, truckCode: truck.TruckCode, seq: 1);
        SeedParcel(db, "CV-20261204-1427", weightKg: 34m, status: ParcelStatus.Loading, truckCode: truck.TruckCode, seq: 2);
        await db.SaveChangesAsync();

        var controller = new TrucksController(db);

        // Lowering to 40 kg succeeds (active weight is 34 kg; historical 10 kg Delivered is excluded)
        var ok40 = await controller.Update(truck.Id, new UpdateTruckRequest
        {
            TruckCode = truck.TruckCode,
            RegistrationNumber = truck.RegistrationNumber,
            TruckType = truck.TruckType,
            LengthM = 5m,
            WidthM = 2m,
            HeightM = 2m,
            MaxWeightCapacityKg = 40m,
            Status = TruckStatus.Available
        });
        var updated = Assert.IsType<TruckResponse>(ok40.Value);
        Assert.Equal(40m, updated.MaxWeightCapacityKg);
        Assert.Equal(6m, updated.RemainingWeight);

        // Lowering to 30 kg fails (< 34 kg active weight)
        var fail30 = await controller.Update(truck.Id, new UpdateTruckRequest
        {
            TruckCode = truck.TruckCode,
            RegistrationNumber = truck.RegistrationNumber,
            TruckType = truck.TruckType,
            LengthM = 5m,
            WidthM = 2m,
            HeightM = 2m,
            MaxWeightCapacityKg = 30m,
            Status = TruckStatus.Available
        });
        Assert.IsType<ConflictObjectResult>(fail30.Result);

        // Even after removing active parcel, Delivered history still blocks TruckCode rename and Delete
        var active = await db.Parcels.SingleAsync(p => p.TrackingNumber == "CV-20261204-1427");
        db.Parcels.Remove(active);
        await db.SaveChangesAsync();

        var renameBlocked = await controller.Update(truck.Id, new UpdateTruckRequest
        {
            TruckCode = "IT1-RENAMED",
            RegistrationNumber = truck.RegistrationNumber,
            TruckType = truck.TruckType,
            LengthM = 5m,
            WidthM = 2m,
            HeightM = 2m,
            MaxWeightCapacityKg = 40m,
            Status = TruckStatus.Available
        });
        Assert.IsType<ConflictObjectResult>(renameBlocked.Result);

        var deleteBlocked = await controller.Delete(truck.Id);
        Assert.IsType<ConflictObjectResult>(deleteBlocked);
    }

    [Fact]
    public async Task ParcelsController_CapacityCheckIgnoresDeliveredAndEnforcesActiveLimit()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "IT1-8123", capKg: 100m);
        SeedParcel(db, "ITP1-8123", weightKg: 10m, status: ParcelStatus.Delivered, truckCode: truck.TruckCode, seq: 1);
        SeedParcel(db, "CV-20261204-1427", weightKg: 34m, status: ParcelStatus.Loading, truckCode: truck.TruckCode, seq: 2);
        await db.SaveChangesAsync();

        var controller = new ParcelsController(db);

        // 34 active + 67 new = 101 > 100 -> 409 Conflict
        var over = await controller.Create(new CreateParcelRequest
        {
            TrackingNumber = "P-OVER-67",
            Destination = "Pune",
            LengthM = 0.5m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 67m,
            DeliverySequence = 3,
            Status = ParcelStatus.Received,
            TruckId = truck.TruckCode
        });
        Assert.IsType<ConflictObjectResult>(over.Result);

        // 34 active + 66 new = 100 <= 100 -> 201 Created (10 kg Delivered ignored)
        var exact = await controller.Create(new CreateParcelRequest
        {
            TrackingNumber = "P-EXACT-66",
            Destination = "Pune",
            LengthM = 0.5m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 66m,
            DeliverySequence = 4,
            Status = ParcelStatus.Received,
            TruckId = truck.TruckCode
        });
        Assert.IsType<CreatedAtActionResult>(exact.Result);
    }

    [Fact]
    public async Task LoadPlanService_GenerateAndConfirmIgnoreDeliveredWeight_AndPreserveTruckStatus()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "IT1-8123", capKg: 100m, status: TruckStatus.Available);
        SeedParcel(db, "ITP1-8123", weightKg: 10m, status: ParcelStatus.Delivered, truckCode: truck.TruckCode, seq: 1);
        SeedParcel(db, "CV-20261204-1427", weightKg: 34m, status: ParcelStatus.Loading, truckCode: truck.TruckCode, seq: 2);
        var newParcel = SeedParcel(db, "P-NEW-66", weightKg: 66m, status: ParcelStatus.Received, truckCode: null, seq: 3);
        await db.SaveChangesAsync();

        var service = new LoadPlanService(db, new ExtremePointPackingService());
        var draft = await service.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [newParcel.Id],
            SaveAsDraft = true
        });

        Assert.Single(draft.PlacedParcels);
        Assert.Empty(draft.UnplacedParcels);

        var confirmed = await service.ConfirmAsync(draft.Id!.Value);
        Assert.Equal(LoadingPlanStatus.Confirmed, confirmed.Status);

        var reloadedTruck = await db.Trucks.SingleAsync(t => t.Id == truck.Id);
        Assert.Equal(TruckStatus.Available, reloadedTruck.Status);
    }

    [Fact]
    public async Task RoutesController_AssignParcelEnforcesTotalActiveTruckCapacityAcrossRoutes()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "IT1-8123", capKg: 100m);
        SeedParcel(db, "P-DELIV-80", weightKg: 80m, status: ParcelStatus.Delivered, truckCode: truck.TruckCode, seq: 1);
        var p1 = SeedParcel(db, "P-R1-60", weightKg: 60m, status: ParcelStatus.Loaded, truckCode: truck.TruckCode, seq: 2);
        var p2 = SeedParcel(db, "P-R2-50", weightKg: 50m, status: ParcelStatus.Loaded, truckCode: truck.TruckCode, seq: 3);

        var r1 = new Models.Route { Id = Guid.NewGuid(), RouteCode = "RT-1", RouteName = "Route 1", TruckId = truck.Id, Status = RouteStatus.Planned };
        var r2 = new Models.Route { Id = Guid.NewGuid(), RouteCode = "RT-2", RouteName = "Route 2", TruckId = truck.Id, Status = RouteStatus.Planned };
        var s1 = new RouteStop { Id = Guid.NewGuid(), RouteId = r1.Id, StopName = "Stop 1", Destination = "Mumbai", SequenceNumber = 1, Status = RouteStopStatus.Pending };
        var s2 = new RouteStop { Id = Guid.NewGuid(), RouteId = r2.Id, StopName = "Stop 2", Destination = "Pune", SequenceNumber = 1, Status = RouteStopStatus.Pending };
        db.Routes.AddRange(r1, r2);
        db.RouteStops.AddRange(s1, s2);
        db.RouteStopParcels.Add(new RouteStopParcel { Id = Guid.NewGuid(), RouteStopId = s1.Id, ParcelId = p1.Id, AssignedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var controller = new RoutesController(db, new AlertService(db));

        // 60 kg (active on truck via Route 1) + 50 kg (Route 2) = 110 > 100 -> 409 Conflict
        var blocked = await controller.AssignParcel(r2.Id, s2.Id, p2.Id);
        Assert.IsType<ConflictObjectResult>(blocked.Result);

        // Lower p2 weight to 40 kg (60 + 40 = 100 <= 100; 80 kg Delivered ignored) -> 201 Created
        p2.Weight = 40m;
        await db.SaveChangesAsync();

        var allowed = await controller.AssignParcel(r2.Id, s2.Id, p2.Id);
        Assert.IsType<CreatedResult>(allowed.Result);
    }

    [Fact]
    public async Task AlertsAndControlTower_IgnoreDeliveredWeight_AndStopCompletionResolvesCapacityAlert()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "IT1-8123", capKg: 100m, status: TruckStatus.Available);
        // 80 kg Delivered + 30 kg Loading => active load is 30 kg (30%), NOT 110 kg
        SeedParcel(db, "P-DELIV-80", weightKg: 80m, status: ParcelStatus.Delivered, truckCode: truck.TruckCode, seq: 1);
        var p30 = SeedParcel(db, "P-ACT-30", weightKg: 30m, status: ParcelStatus.Loading, truckCode: truck.TruckCode, seq: 2);
        await db.SaveChangesAsync();

        var alertService = new AlertService(db);
        await alertService.SyncTruckCapacityAlertAsync(truck.TruckCode);
        Assert.Empty(await db.Alerts.ToListAsync());

        var analyzer = new ControlTowerAnalyzerService(db, Options.Create(new ControlTowerOptions()));
        var analysis = await analyzer.AnalyzeAsync();
        Assert.DoesNotContain(analysis.Exceptions, e => e.RuleCode == ControlTowerAnalyzerService.RuleCodes.TruckCapacityRisk);

        // Now add a 65 kg active parcel (30 + 65 = 95 kg => 95% High capacity alert)
        var p65 = SeedParcel(db, "P-ACT-65", weightKg: 65m, status: ParcelStatus.Loaded, truckCode: truck.TruckCode, seq: 3);
        var route = new Models.Route { Id = Guid.NewGuid(), RouteCode = "RT-COMP", RouteName = "Complete Route", TruckId = truck.Id, Status = RouteStatus.InProgress };
        var stop = new RouteStop { Id = Guid.NewGuid(), RouteId = route.Id, StopName = "Drop 1", Destination = "Mumbai", SequenceNumber = 1, Status = RouteStopStatus.Arrived };
        db.Routes.Add(route);
        db.RouteStops.Add(stop);
        db.RouteStopParcels.Add(new RouteStopParcel { Id = Guid.NewGuid(), RouteStopId = stop.Id, ParcelId = p65.Id, AssignedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        await alertService.SyncTruckCapacityAlertAsync(truck.TruckCode);
        var activeAlert = await db.Alerts.SingleAsync();
        Assert.Equal(AlertType.TruckWeightCapacityNearLimit, activeAlert.AlertType);
        Assert.Equal(AlertStatus.New, activeAlert.Status);

        // Complete the stop -> p65 becomes Delivered, active load drops to 30%, alert auto-resolves, truck status stays Available
        var routesController = new RoutesController(db, alertService);
        var compRes = await routesController.UpdateStop(route.Id, stop.Id, new UpdateRouteStopRequest
        {
            StopName = stop.StopName,
            Destination = stop.Destination,
            SequenceNumber = 1,
            Status = RouteStopStatus.Completed
        });
        Assert.IsType<RouteStopResponse>(compRes.Value);

        var reloadedAlert = await db.Alerts.SingleAsync(a => a.Id == activeAlert.Id);
        Assert.Equal(AlertStatus.Resolved, reloadedAlert.Status);

        var reloadedP65 = await db.Parcels.SingleAsync(p => p.Id == p65.Id);
        Assert.Equal(ParcelStatus.Delivered, reloadedP65.Status);
        Assert.Equal(truck.TruckCode, reloadedP65.TruckId);

        var reloadedTruck = await db.Trucks.SingleAsync(t => t.Id == truck.Id);
        Assert.Equal(TruckStatus.Available, reloadedTruck.Status);
    }

    [Fact]
    public async Task ParcelsController_UpdateExcludesSelfAndAllowsTransitionToDeliveredWithoutFalseCapacityRejection()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "IT1-8123", capKg: 100m);
        SeedParcel(db, "P-DELIV-30", weightKg: 30m, status: ParcelStatus.Delivered, truckCode: truck.TruckCode, seq: 1);
        SeedParcel(db, "P-OTHER-40", weightKg: 40m, status: ParcelStatus.Loading, truckCode: truck.TruckCode, seq: 2);
        var pSelf = SeedParcel(db, "P-SELF-50", weightKg: 50m, status: ParcelStatus.Loading, truckCode: truck.TruckCode, seq: 3);
        await db.SaveChangesAsync();

        var controller = new ParcelsController(db);

        // Updating pSelf from 50 kg -> 60 kg (40 other + 60 self = 100 <= 100; excludes own old 50 kg and 30 kg Delivered) -> 200 OK
        var okUpdate = await controller.Update(pSelf.Id, new UpdateParcelRequest
        {
            TrackingNumber = pSelf.TrackingNumber,
            Destination = pSelf.Destination,
            LengthM = 0.5m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 60m,
            DeliverySequence = 3,
            Status = ParcelStatus.Loading,
            TruckId = truck.TruckCode
        });
        var updated = Assert.IsType<ParcelResponse>(okUpdate.Value);
        Assert.Equal(60m, updated.WeightKg);

        // Updating pSelf from 60 kg -> 61 kg (40 + 61 = 101 > 100) -> 409 Conflict
        var overUpdate = await controller.Update(pSelf.Id, new UpdateParcelRequest
        {
            TrackingNumber = pSelf.TrackingNumber,
            Destination = pSelf.Destination,
            LengthM = 0.5m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 61m,
            DeliverySequence = 3,
            Status = ParcelStatus.Loading,
            TruckId = truck.TruckCode
        });
        Assert.IsType<ConflictObjectResult>(overUpdate.Result);

        // Updating pSelf to Delivered even when weight is 70 kg (would exceed if counted active) succeeds and preserves TruckId
        var toDelivered = await controller.Update(pSelf.Id, new UpdateParcelRequest
        {
            TrackingNumber = pSelf.TrackingNumber,
            Destination = pSelf.Destination,
            LengthM = 0.5m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 70m,
            DeliverySequence = 3,
            Status = ParcelStatus.Delivered,
            TruckId = truck.TruckCode
        });
        var delivered = Assert.IsType<ParcelResponse>(toDelivered.Value);
        Assert.Equal(ParcelStatus.Delivered, delivered.Status);
        Assert.Equal(truck.TruckCode, delivered.TruckId);
    }

    [Fact]
    public async Task RoutesController_AssignParcelEnforcesCombinedActiveLoadAcrossTwoRoutes_20Plus30()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "IT1-8123", capKg: 100m);
        var pCurRoute = SeedParcel(db, "P-CUR-20", weightKg: 20m, status: ParcelStatus.Loaded, truckCode: truck.TruckCode, seq: 1);
        var pOtherRoute = SeedParcel(db, "P-OTH-30", weightKg: 30m, status: ParcelStatus.Loaded, truckCode: truck.TruckCode, seq: 2);
        var pNew = SeedParcel(db, "P-NEW-51", weightKg: 51m, status: ParcelStatus.Loaded, truckCode: truck.TruckCode, seq: 3);

        var rCur = new Models.Route { Id = Guid.NewGuid(), RouteCode = "RT-CUR", RouteName = "Current Route", TruckId = truck.Id, Status = RouteStatus.Planned };
        var rOther = new Models.Route { Id = Guid.NewGuid(), RouteCode = "RT-OTH", RouteName = "Other Route", TruckId = truck.Id, Status = RouteStatus.Planned };
        var sCur = new RouteStop { Id = Guid.NewGuid(), RouteId = rCur.Id, StopName = "Cur Stop", Destination = "Mumbai", SequenceNumber = 1, Status = RouteStopStatus.Pending };
        var sOther = new RouteStop { Id = Guid.NewGuid(), RouteId = rOther.Id, StopName = "Other Stop", Destination = "Pune", SequenceNumber = 1, Status = RouteStopStatus.Pending };
        db.Routes.AddRange(rCur, rOther);
        db.RouteStops.AddRange(sCur, sOther);
        db.RouteStopParcels.AddRange(
            new RouteStopParcel { Id = Guid.NewGuid(), RouteStopId = sCur.Id, ParcelId = pCurRoute.Id, AssignedAt = DateTimeOffset.UtcNow },
            new RouteStopParcel { Id = Guid.NewGuid(), RouteStopId = sOther.Id, ParcelId = pOtherRoute.Id, AssignedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var controller = new RoutesController(db, new AlertService(db));

        // 20 kg (current route) + 30 kg (other route) + 51 kg = 101 > 100 -> 409 Conflict
        var blocked = await controller.AssignParcel(rCur.Id, sCur.Id, pNew.Id);
        Assert.IsType<ConflictObjectResult>(blocked.Result);

        // Same scenario with 50 kg (20 + 30 + 50 = 100 <= 100) -> 201 Created
        pNew.Weight = 50m;
        await db.SaveChangesAsync();

        var allowed = await controller.AssignParcel(rCur.Id, sCur.Id, pNew.Id);
        Assert.IsType<CreatedResult>(allowed.Result);
    }

    [Fact]
    public void ControlTowerContextBuilder_ExcludesDeliveredParcelsFromAssignedTruckWeight()
    {
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "IT1-8123",
            RegistrationNumber = "REG-IT1-8123",
            TruckType = "Box Truck",
            Length = 5m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 100m,
            Status = TruckStatus.Available
        };
        var delivered = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "ITP1-8123",
            Weight = 10m,
            Status = ParcelStatus.Delivered,
            TruckId = truck.TruckCode
        };
        var active = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CV-20261204-1427",
            Weight = 34m,
            Status = ParcelStatus.Loading,
            TruckId = truck.TruckCode
        };

        var analysis = new ControlTowerAnalysisResult
        {
            Summary = new ControlTowerSummaryDto { AnalyzedAtUtc = DateTime.UtcNow },
            Exceptions = []
        };
        var brief = new ControlTowerOperationalBriefDto { OverallHealthStatus = "Healthy" };
        var snapshot = new ControlTowerOperationalSnapshot([delivered, active], [truck], []);

        var builder = new ControlTowerContextBuilder();
        var json = builder.BuildCompactJsonContext(analysis, brief, snapshot);

        using var doc = JsonDocument.Parse(json);
        var truckElem = doc.RootElement
            .GetProperty("fleetAndInventory")
            .GetProperty("trucks")[0];

        Assert.Equal("IT1-8123", truckElem.GetProperty("truckCode").GetString());
        Assert.Equal(34m, truckElem.GetProperty("assignedWeightKg").GetDecimal());
    }
}
