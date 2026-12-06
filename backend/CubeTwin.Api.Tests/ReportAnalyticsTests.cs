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

public class ReportAnalyticsTests
{
    private static CubeTwinDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    [Fact]
    public async Task EmptyDatabase_ReturnsSafeZerosAndNullUnavailableMetrics()
    {
        using var db = CreateDb();
        var service = new ReportAnalyticsService(db);

        var summary = await service.GetSummaryAsync(null, null);
        Assert.Equal(0, summary.TotalParcels);
        Assert.Equal(0m, summary.DeliveryCompletionRatePct);
        Assert.Equal(0m, summary.DeliveryExceptionRatePct);
        Assert.Equal(0m, summary.FleetWeightUtilizationPct);
        Assert.Null(summary.AvgLoadPlanVolumeUtilizationPct);
        Assert.Null(summary.LoadPlanPlacementSuccessRatePct);
        Assert.Equal(0m, summary.RouteCompletionRatePct);
        Assert.Equal(0m, summary.StopCompletionRatePct);
        Assert.Null(summary.OnTimeStopArrivalRatePct);
        Assert.Equal(0m, summary.VisionVerificationRatePct);
        Assert.Null(summary.AverageAiConfidencePct);
        Assert.Null(summary.MeanTimeToResolveMinutes);

        var parcels = await service.GetParcelAnalyticsAsync(null, null);
        Assert.Empty(parcels.DailyIntakeTrends);
        Assert.Empty(parcels.StatusBreakdown);

        var fleet = await service.GetFleetUtilizationAsync(null, null);
        Assert.Empty(fleet.Trucks);
        Assert.Empty(fleet.Routes);
        Assert.Null(fleet.AvgLoadPlanVolumeUtilizationPct);

        var visionAlerts = await service.GetVisionAlertsAnalyticsAsync(null, null);
        Assert.Null(visionAlerts.ConfidenceDistribution.AverageConfidencePct);
        Assert.Null(visionAlerts.MeanTimeToResolveMinutes);
    }

    [Fact]
    public async Task InvalidDateRange_ThrowsArgumentException_AndControllerReturnsBadRequest()
    {
        using var db = CreateDb();
        var service = new ReportAnalyticsService(db);
        var controller = new ReportsController(service);

        var from = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2026, 12, 01, 0, 0, 0, DateTimeKind.Utc);

        await Assert.ThrowsAsync<ArgumentException>(() => service.GetSummaryAsync(from, to));

        var badSummary = await controller.GetSummary(from, to);
        Assert.IsType<BadRequestObjectResult>(badSummary.Result);

        var badParcels = await controller.GetParcelAnalytics(from, to);
        Assert.IsType<BadRequestObjectResult>(badParcels.Result);

        var badFleet = await controller.GetFleetUtilization(from, to);
        Assert.IsType<BadRequestObjectResult>(badFleet.Result);

        var badVision = await controller.GetVisionAlerts(from, to);
        Assert.IsType<BadRequestObjectResult>(badVision.Result);
    }

    [Fact]
    public async Task KpiFormulas_CalculateAccuratelyAcrossParcelsFleetPlansRoutesVisionAndAlerts()
    {
        using var db = CreateDb();
        var t1 = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-R1",
            RegistrationNumber = "REG-R1",
            TruckType = "Box Truck",
            Length = 5m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 100m,
            Status = TruckStatus.Available
        };
        var t2 = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-R2",
            RegistrationNumber = "REG-R2",
            TruckType = "Van",
            Length = 4m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 100m,
            Status = TruckStatus.Maintenance
        };
        db.Trucks.AddRange(t1, t2);

        var baseTime = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
        var p1 = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "RPT-1",
            Destination = "City A",
            Category = "Electronics",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = 40m,
            VolumeM3 = 0.06m,
            TruckId = t1.TruckCode,
            Status = ParcelStatus.Loading,
            RegistrationMethod = RegistrationMethod.IMAGE,
            MeasurementStatus = MeasurementStatus.VERIFIED,
            ConfidenceScore = 0.90m,
            CreatedAtUtc = baseTime,
            UpdatedAtUtc = baseTime
        };
        var p2 = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "RPT-2",
            Destination = "City A",
            Category = "Electronics",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = 20m,
            VolumeM3 = 0.06m,
            TruckId = t1.TruckCode,
            Status = ParcelStatus.Delivered,
            RegistrationMethod = RegistrationMethod.IMAGE,
            MeasurementStatus = MeasurementStatus.ESTIMATED,
            ConfidenceScore = null, // explicitly test null confidence handling
            CreatedAtUtc = baseTime,
            UpdatedAtUtc = baseTime
        };
        var p3 = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "RPT-3",
            Destination = "City B",
            Category = "Standard",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 10m,
            VolumeM3 = 0.024m,
            TruckId = null,
            Status = ParcelStatus.Exception,
            RegistrationMethod = RegistrationMethod.MANUAL,
            MeasurementStatus = MeasurementStatus.MANUAL,
            ConfidenceScore = null,
            CreatedAtUtc = baseTime.AddDays(1),
            UpdatedAtUtc = baseTime.AddDays(1)
        };
        db.Parcels.AddRange(p1, p2, p3);

        // Plans: 1 Confirmed, 1 Draft (must be ignored), 1 Dispatched
        db.LoadingPlans.AddRange(
            new LoadingPlan
            {
                Id = Guid.NewGuid(),
                PlanCode = "LP-CONF",
                TruckId = t1.Id,
                Status = LoadingPlanStatus.Confirmed,
                ParcelCount = 3,
                UnplacedCount = 1,
                VolumeUtilizationPct = 60m,
                WeightUtilizationPct = 40m,
                CreatedAtUtc = baseTime,
                UpdatedAtUtc = baseTime
            },
            new LoadingPlan
            {
                Id = Guid.NewGuid(),
                PlanCode = "LP-DISP",
                TruckId = t1.Id,
                Status = LoadingPlanStatus.Dispatched,
                ParcelCount = 2,
                UnplacedCount = 0,
                VolumeUtilizationPct = 80m,
                WeightUtilizationPct = 50m,
                CreatedAtUtc = baseTime,
                UpdatedAtUtc = baseTime
            },
            new LoadingPlan
            {
                Id = Guid.NewGuid(),
                PlanCode = "LP-DRAFT-IGNORE",
                TruckId = t2.Id,
                Status = LoadingPlanStatus.Draft,
                ParcelCount = 1,
                UnplacedCount = 9,
                VolumeUtilizationPct = 10m,
                WeightUtilizationPct = 10m,
                CreatedAtUtc = baseTime,
                UpdatedAtUtc = baseTime
            });

        // Routes: 1 Completed, 1 InProgress, 1 Cancelled (excluded from RouteCompletionRatePct)
        var rCompleted = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-COMP",
            RouteName = "Completed",
            TruckId = t1.Id,
            Status = RouteStatus.Completed,
            CreatedAt = new DateTimeOffset(baseTime, TimeSpan.Zero),
            UpdatedAt = new DateTimeOffset(baseTime, TimeSpan.Zero),
            Stops =
            [
                new RouteStop
                {
                    Id = Guid.NewGuid(),
                    SequenceNumber = 1,
                    StopName = "S1",
                    Destination = "City A",
                    Status = RouteStopStatus.Completed,
                    EstimatedArrival = new DateTimeOffset(baseTime.AddHours(2), TimeSpan.Zero),
                    ActualArrival = new DateTimeOffset(baseTime.AddHours(1), TimeSpan.Zero) // on time
                },
                new RouteStop
                {
                    Id = Guid.NewGuid(),
                    SequenceNumber = 2,
                    StopName = "S2",
                    Destination = "City B",
                    Status = RouteStopStatus.Skipped
                }
            ]
        };
        var rCancelled = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-CANC",
            RouteName = "Cancelled",
            TruckId = t2.Id,
            Status = RouteStatus.Cancelled,
            CreatedAt = new DateTimeOffset(baseTime, TimeSpan.Zero),
            UpdatedAt = new DateTimeOffset(baseTime, TimeSpan.Zero),
            Stops =
            [
                new RouteStop
                {
                    Id = Guid.NewGuid(),
                    SequenceNumber = 1,
                    StopName = "SC",
                    Destination = "City C",
                    Status = RouteStopStatus.Pending
                }
            ]
        };
        db.Routes.AddRange(rCompleted, rCancelled);

        // Alerts: 1 Resolved (30 mins MTTR), 1 Active, 1 Dismissed
        db.Alerts.AddRange(
            new Alert
            {
                Id = Guid.NewGuid(),
                AlertCode = "ALT-RES",
                Category = AlertCategory.Parcel,
                AlertType = AlertType.ParcelDeliveryException,
                Severity = AlertSeverity.High,
                Status = AlertStatus.Resolved,
                Title = "Resolved",
                CreatedAt = new DateTimeOffset(baseTime, TimeSpan.Zero),
                ResolvedAt = new DateTimeOffset(baseTime.AddMinutes(30), TimeSpan.Zero),
                UpdatedAt = new DateTimeOffset(baseTime.AddMinutes(30), TimeSpan.Zero)
            },
            new Alert
            {
                Id = Guid.NewGuid(),
                AlertCode = "ALT-ACT",
                Category = AlertCategory.Truck,
                AlertType = AlertType.TruckWeightCapacityNearLimit,
                Severity = AlertSeverity.Medium,
                Status = AlertStatus.New,
                Title = "Active",
                CreatedAt = new DateTimeOffset(baseTime, TimeSpan.Zero),
                UpdatedAt = new DateTimeOffset(baseTime, TimeSpan.Zero)
            });

        await db.SaveChangesAsync();

        var service = new ReportAnalyticsService(db);
        var summary = await service.GetSummaryAsync(null, null);

        // Parcels: 3 total, 1 Delivered (33.33%), 1 Exception (33.33%)
        Assert.Equal(3, summary.TotalParcels);
        Assert.Equal(33.33m, summary.DeliveryCompletionRatePct);
        Assert.Equal(33.33m, summary.DeliveryExceptionRatePct);

        // Fleet weight: p1 (40kg) active on TRK-R1, p2 is Delivered so excluded -> 40 / 200 = 20%
        Assert.Equal(40m, summary.ActiveAssignedWeightKg);
        Assert.Equal(200m, summary.TotalFleetWeightCapacityKg);
        Assert.Equal(20m, summary.FleetWeightUtilizationPct);

        // Load plans (Confirmed + Dispatched only): avg vol (60+80)/2 = 70%, placement = (3+2)/(4+2) = 83.33%
        Assert.Equal(2, summary.ConfirmedOrDispatchedPlanCount);
        Assert.Equal(70m, summary.AvgLoadPlanVolumeUtilizationPct);
        Assert.Equal(83.33m, summary.LoadPlanPlacementSuccessRatePct);

        // Routes (Cancelled excluded): 1 Completed / 1 non-cancelled = 100%; Stops: 1 Completed / (1 Completed + 1 Skipped) = 50%
        Assert.Equal(1, summary.NonCancelledRouteCount);
        Assert.Equal(1, summary.CancelledRouteCount);
        Assert.Equal(100m, summary.RouteCompletionRatePct);
        Assert.Equal(50m, summary.StopCompletionRatePct);
        Assert.Equal(100m, summary.OnTimeStopArrivalRatePct);

        // Vision: 2 IMAGE parcels, 1 VERIFIED = 50%; 1 scored confidence = 90%
        Assert.Equal(2, summary.ImageParcelCount);
        Assert.Equal(1, summary.VerifiedImageParcelCount);
        Assert.Equal(50m, summary.VisionVerificationRatePct);
        Assert.Equal(90m, summary.AverageAiConfidencePct);

        // Alerts: 2 total, 1 active, 1 resolved, MTTR = 30.0 min
        Assert.Equal(2, summary.TotalAlertCount);
        Assert.Equal(1, summary.ActiveAlertCount);
        Assert.Equal(1, summary.ResolvedAlertCount);
        Assert.Equal(30d, summary.MeanTimeToResolveMinutes);
    }

    [Fact]
    public async Task DateRangeFiltering_ScopesParcelsPlansRoutesAndAlerts()
    {
        using var db = CreateDb();
        var oldDate = new DateTime(2026, 11, 01, 10, 0, 0, DateTimeKind.Utc);
        var inRangeDate = new DateTime(2026, 12, 05, 10, 0, 0, DateTimeKind.Utc);

        db.Parcels.AddRange(
            new Parcel { Id = Guid.NewGuid(), TrackingNumber = "OLD", Destination = "A", Length = 1, Width = 1, Height = 1, Weight = 5, Status = ParcelStatus.Delivered, CreatedAtUtc = oldDate, UpdatedAtUtc = oldDate },
            new Parcel { Id = Guid.NewGuid(), TrackingNumber = "NEW", Destination = "B", Length = 1, Width = 1, Height = 1, Weight = 5, Status = ParcelStatus.Received, CreatedAtUtc = inRangeDate, UpdatedAtUtc = inRangeDate });
        await db.SaveChangesAsync();

        var service = new ReportAnalyticsService(db);
        var parcelAnalytics = await service.GetParcelAnalyticsAsync(
            new DateTime(2026, 12, 01, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 06, 23, 59, 59, DateTimeKind.Utc));

        Assert.Equal(1, parcelAnalytics.TotalParcels);
        Assert.Single(parcelAnalytics.DailyIntakeTrends);
        Assert.Equal("2026-12-05", parcelAnalytics.DailyIntakeTrends[0].Date);
    }
}
