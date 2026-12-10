using System.Text;
using System.Text.Json;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using RouteEntity = CubeTwin.Api.Models.Route;

namespace CubeTwin.Api.Tests;

public class ReportExportTests
{
    private static CubeTwinDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    [Fact]
    public async Task Export_CsvEscapingAndFormulaInjectionProtection_WorksForParcels()
    {
        using var db = CreateDb();
        db.Parcels.Add(new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "EXP-1",
            Name = "=CMD|'/C calc'!A0",
            Category = "+Dangerous",
            Destination = "City, \"West\"\nHub",
            Description = "@Formula",
            ImageReference = "secret/local/path.jpg",
            DetectionMetadataJson = "{\"secret\":true}",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = 12.5m,
            VolumeM3 = 0.06m,
            DeliverySequence = 1,
            Status = ParcelStatus.Received,
            CreatedAtUtc = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc),
            UpdatedAtUtc = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc)
        });
        await db.SaveChangesAsync();

        var controller = new ReportsController(new ReportAnalyticsService(db));
        var action = await controller.Export("parcels", "csv", null, null, CancellationToken.None);

        var file = Assert.IsType<FileContentResult>(action);
        Assert.Equal("text/csv", file.ContentType);
        Assert.StartsWith("cubetwin-parcels-", file.FileDownloadName);
        Assert.EndsWith(".csv", file.FileDownloadName);

        var csvText = Encoding.UTF8.GetString(file.FileContents).TrimStart('\uFEFF');
        Assert.Contains("'=CMD|'/C calc'!A0", csvText);
        Assert.Contains("'+Dangerous", csvText);
        Assert.Contains("\"City, \"\"West\"\"\nHub\"", csvText);
        Assert.DoesNotContain("secret/local/path.jpg", csvText);
        Assert.DoesNotContain("DetectionMetadataJson", csvText);
    }

    [Theory]
    [InlineData("parcels")]
    [InlineData("trucks")]
    [InlineData("routes")]
    [InlineData("loading-plans")]
    [InlineData("alerts")]
    public async Task Export_AllFiveTypes_SupportCsvAndJsonAndEmptyDatasets(string exportType)
    {
        using var db = CreateDb();
        var controller = new ReportsController(new ReportAnalyticsService(db));

        var csvAction = await controller.Export(exportType, "csv", null, null, CancellationToken.None);
        var csvFile = Assert.IsType<FileContentResult>(csvAction);
        Assert.Equal("text/csv", csvFile.ContentType);
        Assert.EndsWith(".csv", csvFile.FileDownloadName);
        var csvText = Encoding.UTF8.GetString(csvFile.FileContents).TrimStart('\uFEFF');
        Assert.Contains("\r\n", csvText); // header row present even when empty

        var jsonAction = await controller.Export(exportType, "json", null, null, CancellationToken.None);
        var jsonFile = Assert.IsType<FileContentResult>(jsonAction);
        Assert.Equal("application/json", jsonFile.ContentType);
        Assert.EndsWith(".json", jsonFile.FileDownloadName);

        using var doc = JsonDocument.Parse(jsonFile.FileContents);
        Assert.Equal(exportType, doc.RootElement.GetProperty("exportType").GetString());
        Assert.Equal(0, doc.RootElement.GetProperty("rowCount").GetInt32());
        Assert.Empty(doc.RootElement.GetProperty("records").EnumerateArray());
    }

    [Fact]
    public async Task Export_JsonExcludesSensitiveAlertFields_AndAppliesDateRangeFiltering()
    {
        using var db = CreateDb();
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-EXP",
            RegistrationNumber = "REG-EXP",
            TruckType = "Van",
            Length = 4m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 300m,
            Status = TruckStatus.Available
        };
        var route = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-EXP",
            RouteName = "Export Route",
            TruckId = truck.Id,
            Truck = truck,
            Status = RouteStatus.InProgress,
            CreatedAt = new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero),
            UpdatedAt = new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero),
            Stops = [new RouteStop { Id = Guid.NewGuid(), SequenceNumber = 1, StopName = "S1", Destination = "D1", Address = "Secret Address", Status = RouteStopStatus.Pending }]
        };
        var plan = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-EXP",
            TruckId = truck.Id,
            Truck = truck,
            RouteId = route.Id,
            Route = route,
            Status = LoadingPlanStatus.Confirmed,
            ParcelCount = 2,
            CreatedAtUtc = new DateTime(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc),
            UpdatedAtUtc = new DateTime(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc)
        };
        var oldAlert = new Alert
        {
            Id = Guid.NewGuid(),
            AlertCode = "ALT-OLD",
            Category = AlertCategory.System,
            AlertType = AlertType.ParcelProcessingFailed,
            Severity = AlertSeverity.Low,
            Status = AlertStatus.New,
            Title = "Old",
            DedupeKey = "secret-dedupe-old",
            CreatedByUserId = Guid.NewGuid(),
            CreatedAt = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero),
            UpdatedAt = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero)
        };
        var inRangeAlert = new Alert
        {
            Id = Guid.NewGuid(),
            AlertCode = "ALT-INRANGE",
            Category = AlertCategory.Route,
            AlertType = AlertType.RouteStopSkipped,
            Severity = AlertSeverity.High,
            Status = AlertStatus.Acknowledged,
            Title = "In Range",
            DedupeKey = "secret-dedupe-inrange",
            CreatedByUserId = Guid.NewGuid(),
            RouteCodeSnapshot = "RT-EXP",
            CreatedAt = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero),
            UpdatedAt = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero)
        };
        db.Trucks.Add(truck);
        db.Routes.Add(route);
        db.LoadingPlans.Add(plan);
        db.Alerts.AddRange(oldAlert, inRangeAlert);
        await db.SaveChangesAsync();

        var controller = new ReportsController(new ReportAnalyticsService(db));
        var from = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);

        var alertsAction = await controller.Export("alerts", "json", from, to, CancellationToken.None);
        var alertsFile = Assert.IsType<FileContentResult>(alertsAction);
        var alertsJson = Encoding.UTF8.GetString(alertsFile.FileContents);

        Assert.Contains("ALT-INRANGE", alertsJson);
        Assert.DoesNotContain("ALT-OLD", alertsJson);
        Assert.DoesNotContain("secret-dedupe-inrange", alertsJson);
        Assert.DoesNotContain("createdByUserId", alertsJson);

        var routesAction = await controller.Export("routes", "json", from, to, CancellationToken.None);
        var routesJson = Encoding.UTF8.GetString(Assert.IsType<FileContentResult>(routesAction).FileContents);
        Assert.Contains("RT-EXP", routesJson);
        Assert.DoesNotContain("Secret Address", routesJson);

        var plansAction = await controller.Export("loading-plans", "json", from, to, CancellationToken.None);
        var plansJson = Encoding.UTF8.GetString(Assert.IsType<FileContentResult>(plansAction).FileContents);
        Assert.Contains("LP-EXP", plansJson);
        Assert.Contains("RT-EXP", plansJson);
    }

    [Fact]
    public async Task Export_InvalidParameters_ReturnsBadRequest()
    {
        using var db = CreateDb();
        var controller = new ReportsController(new ReportAnalyticsService(db));

        Assert.IsType<BadRequestObjectResult>(await controller.Export("unknown", "csv"));
        Assert.IsType<BadRequestObjectResult>(await controller.Export("parcels", "xml"));
        Assert.IsType<BadRequestObjectResult>(await controller.Export(
            "parcels",
            "csv",
            new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
    }
}
