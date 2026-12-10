using System.Text.Json;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;
using RouteEntity = CubeTwin.Api.Models.Route;

namespace CubeTwin.Api.Tests;

public class ControlTowerPhase5Step1Tests
{
    private static CubeTwinDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    [Fact]
    public async Task GetOperationalSnapshotAsync_LoadsRoutesStopsStopParcelsLoadingPlanRouteIdAndActiveAlerts()
    {
        using var db = CreateDb();
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-CT5",
            RegistrationNumber = "REG-CT5",
            TruckType = "Box Truck",
            Length = 5m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 500m,
            Status = TruckStatus.Available
        };
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CT5-PKG-1",
            Destination = "Beach Hub",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 12m,
            DeliverySequence = 2,
            TruckId = truck.TruckCode,
            MeasurementStatus = MeasurementStatus.VERIFIED,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        var route = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-CT5",
            RouteName = "Control Tower Route",
            TruckId = truck.Id,
            Status = RouteStatus.InProgress,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var stop2 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            SequenceNumber = 2,
            StopName = "Second Stop",
            Destination = "Beach Hub",
            Address = "123 Sensitive Private St",
            Status = RouteStopStatus.Pending
        };
        var stop1 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            SequenceNumber = 1,
            StopName = "First Stop",
            Destination = "City Hub",
            Status = RouteStopStatus.Completed
        };
        var sp = new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop2.Id,
            ParcelId = parcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        };
        var plan = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-CT5-1",
            TruckId = truck.Id,
            RouteId = route.Id,
            Status = LoadingPlanStatus.Confirmed,
            ParcelCount = 1,
            Items =
            [
                new LoadingPlanItem
                {
                    Id = Guid.NewGuid(),
                    ParcelId = parcel.Id,
                    IsPlaced = true,
                    RouteStopSequence = 2,
                    RouteStopName = "Second Stop"
                }
            ]
        };
        var activeAlert = new Alert
        {
            Id = Guid.NewGuid(),
            AlertCode = "ALT-CT5-ACTIVE",
            Category = AlertCategory.Truck,
            AlertType = AlertType.TruckWeightCapacityNearLimit,
            Severity = AlertSeverity.High,
            Status = AlertStatus.New,
            Title = "Truck near capacity",
            Message = "Weight threshold warning",
            DedupeKey = "secret-dedupe-key",
            CreatedByUserId = Guid.NewGuid(),
            TruckId = truck.Id,
            TruckCodeSnapshot = truck.TruckCode,
            RouteId = route.Id,
            RouteCodeSnapshot = route.RouteCode,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var resolvedAlert = new Alert
        {
            Id = Guid.NewGuid(),
            AlertCode = "ALT-CT5-RESOLVED",
            Category = AlertCategory.Parcel,
            AlertType = AlertType.ParcelDimensionVerificationRequired,
            Severity = AlertSeverity.Low,
            Status = AlertStatus.Resolved,
            Title = "Old resolved alert",
            Message = "Already resolved",
            CreatedAt = DateTimeOffset.UtcNow.AddHours(-2),
            UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1)
        };

        db.Trucks.Add(truck);
        db.Parcels.Add(parcel);
        db.Routes.Add(route);
        db.RouteStops.AddRange(stop2, stop1);
        db.RouteStopParcels.Add(sp);
        db.LoadingPlans.Add(plan);
        db.Alerts.AddRange(activeAlert, resolvedAlert);
        await db.SaveChangesAsync();

        var analyzer = new ControlTowerAnalyzerService(db, Options.Create(new ControlTowerOptions()));
        var snapshot = await analyzer.GetOperationalSnapshotAsync();

        Assert.Single(snapshot.Parcels);
        Assert.Single(snapshot.Trucks);
        Assert.Single(snapshot.LoadingPlans);
        Assert.Equal(route.Id, snapshot.LoadingPlans[0].RouteId);

        Assert.NotNull(snapshot.Routes);
        Assert.Single(snapshot.Routes!);
        Assert.Equal(2, snapshot.Routes[0].Stops.Count);
        Assert.Single(snapshot.Routes[0].Stops.Single(s => s.Id == stop2.Id).StopParcels);

        Assert.NotNull(snapshot.ActiveAlerts);
        Assert.Single(snapshot.ActiveAlerts!);
        Assert.Equal(activeAlert.Id, snapshot.ActiveAlerts[0].Id);
    }

    [Fact]
    public void BuildCompactJsonContext_SerializesOrderedStopsRouteLinksAndActiveAlertsWithoutSensitiveFields()
    {
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-JSON",
            TruckType = "Van",
            Length = 4m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 300m,
            Status = TruckStatus.Available
        };
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "PKG-JSON-1",
            Weight = 15m,
            Status = ParcelStatus.Loading,
            MeasurementStatus = MeasurementStatus.VERIFIED,
            TruckId = truck.TruckCode
        };
        var routeId = Guid.NewGuid();
        var stop1 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = routeId,
            SequenceNumber = 1,
            StopName = "Alpha",
            Destination = "City A",
            Status = RouteStopStatus.Completed
        };
        var stop2 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = routeId,
            SequenceNumber = 2,
            StopName = "Beta",
            Destination = "City B",
            Address = "Private Address Should Not Leak",
            Status = RouteStopStatus.Pending,
            StopParcels =
            [
                new RouteStopParcel
                {
                    Id = Guid.NewGuid(),
                    ParcelId = parcel.Id
                }
            ]
        };
        var route = new RouteEntity
        {
            Id = routeId,
            RouteCode = "RT-JSON",
            RouteName = "Alpha-Beta",
            TruckId = truck.Id,
            Status = RouteStatus.InProgress,
            Stops = [stop2, stop1]
        };
        var plan = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-JSON-1",
            TruckId = truck.Id,
            RouteId = routeId,
            Status = LoadingPlanStatus.Confirmed,
            ParcelCount = 1,
            Items =
            [
                new LoadingPlanItem
                {
                    Id = Guid.NewGuid(),
                    ParcelId = parcel.Id,
                    IsPlaced = true,
                    RouteStopSequence = 2
                }
            ]
        };
        var alert = new Alert
        {
            Id = Guid.NewGuid(),
            AlertCode = "ALT-JSON-1",
            Category = AlertCategory.Route,
            AlertType = AlertType.RouteStopSkipped,
            Severity = AlertSeverity.Medium,
            Status = AlertStatus.Acknowledged,
            Title = "Route stop delayed",
            DedupeKey = "secret-dedupe-key",
            CreatedByUserId = Guid.NewGuid(),
            RouteCodeSnapshot = "RT-JSON",
            CreatedAt = DateTimeOffset.UtcNow
        };

        var snapshot = new ControlTowerOperationalSnapshot(
            [parcel],
            [truck],
            [plan],
            [route],
            [alert]);
        var analysis = new ControlTowerAnalysisResult();
        var brief = new ControlTowerOperationalBriefDto();

        var json = new ControlTowerContextBuilder().BuildCompactJsonContext(analysis, brief, snapshot);

        Assert.DoesNotContain("Private Address Should Not Leak", json);
        Assert.DoesNotContain("secret-dedupe-key", json);

        using var doc = JsonDocument.Parse(json);
        var fleet = doc.RootElement.GetProperty("fleetAndInventory");
        Assert.Equal(1, fleet.GetProperty("routeCount").GetInt32());
        Assert.Equal(1, fleet.GetProperty("activeAlertCount").GetInt32());

        var serializedRoute = fleet.GetProperty("routes")[0];
        Assert.Equal("RT-JSON", serializedRoute.GetProperty("routeCode").GetString());
        var stops = serializedRoute.GetProperty("stops");
        Assert.Equal(1, stops[0].GetProperty("sequenceNumber").GetInt32());
        Assert.Equal(2, stops[1].GetProperty("sequenceNumber").GetInt32());
        Assert.Equal(parcel.Id.ToString(), stops[1].GetProperty("parcelIds")[0].GetString());

        var serializedPlan = fleet.GetProperty("loadingPlans")[0];
        Assert.Equal(routeId.ToString(), serializedPlan.GetProperty("routeId").GetString());
        Assert.Equal(2, serializedPlan.GetProperty("routeStopSequences")[0].GetInt32());

        var serializedAlert = fleet.GetProperty("activeAlerts")[0];
        Assert.Equal("ALT-JSON-1", serializedAlert.GetProperty("alertCode").GetString());
        Assert.Equal("Acknowledged", serializedAlert.GetProperty("status").GetString());
    }

    [Fact]
    public void LlmValidator_AllowsRouteAndAlertEntityIdsInAskResponse()
    {
        var routeId = Guid.NewGuid();
        var alertId = Guid.NewGuid();
        var route = new RouteEntity { Id = routeId, RouteCode = "RT-VAL", RouteName = "Validation Route", Stops = [] };
        var alert = new Alert { Id = alertId, AlertCode = "ALT-VAL", Title = "Alert" };
        var snapshot = new ControlTowerOperationalSnapshot([], [], [], [route], [alert]);

        var raw = JsonSerializer.Serialize(new
        {
            answer = "Route RT-VAL has 1 active alert ALT-VAL.",
            supportingFacts = new[] { "Route RT-VAL is tracked." },
            referencedExceptionIds = Array.Empty<string>(),
            referencedEntityIds = new[] { routeId.ToString(), alertId.ToString() },
            recommendedActions = Array.Empty<object>(),
            unavailableDataNotes = Array.Empty<string>()
        });

        var analysis = new ControlTowerAnalysisResult();
        var contextJson = new ControlTowerContextBuilder().BuildCompactJsonContext(
            analysis,
            new ControlTowerOperationalBriefDto(),
            snapshot);

        var validator = new ControlTowerLlmValidator();
        var result = validator.ValidateAskResponse(
            raw,
            analysis,
            snapshot,
            contextJson,
            "Gemini",
            "gemini-3.5-flash-lite");

        Assert.True(result.IsValid);
        Assert.NotNull(result.Value);
    }
}
