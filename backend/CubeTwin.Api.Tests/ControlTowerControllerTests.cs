using System.Text.Json;
using System.Text.Json.Serialization;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace CubeTwin.Api.Tests;

public class ControlTowerControllerTests
{
    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static ControlTowerController CreateController(CubeTwinDbContext db)
    {
        var analyzer = new ControlTowerAnalyzerService(
            db,
            Options.Create(new ControlTowerOptions()),
            new ControlTowerExplanationService());
        var brief = new ControlTowerOperationalBriefService();
        return new ControlTowerController(analyzer, brief);
    }

    private static async Task SeedMultiSeverityScenarioAsync(CubeTwinDbContext db)
    {
        var now = DateTime.UtcNow;
        var maintTruck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-API-M",
            RegistrationNumber = "MH-01-APIM",
            TruckType = "Box Truck",
            Length = 6m,
            Width = 2.2m,
            Height = 2.4m,
            MaxWeightCapacity = 100m,
            Status = TruckStatus.Maintenance
        };
        db.Trucks.Add(maintTruck);

        db.Parcels.AddRange(
            new Parcel
            {
                Id = Guid.NewGuid(),
                TrackingNumber = "API-EX-1",
                Destination = "Mumbai",
                Weight = 10m,
                Status = ParcelStatus.Exception,
                MeasurementStatus = MeasurementStatus.MANUAL,
                TruckId = "TRK-API-M",
                CreatedAtUtc = now.AddMinutes(-10),
                UpdatedAtUtc = now.AddMinutes(-10)
            },
            new Parcel
            {
                Id = Guid.NewGuid(),
                TrackingNumber = "API-PEND-1",
                Destination = "Pune",
                Weight = 5m,
                Status = ParcelStatus.Received,
                MeasurementStatus = MeasurementStatus.PENDING,
                CreatedAtUtc = now.AddHours(-2),
                UpdatedAtUtc = now.AddHours(-2) // > 30m -> Warning
            });

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task GetOverview_NoExceptions_ReturnsHealthyZeroCounts()
    {
        await using var db = CreateInMemoryDb();
        var controller = CreateController(db);

        var actionResult = await controller.GetOverview(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
        var overview = Assert.IsType<ControlTowerOverviewResponse>(ok.Value);
        Assert.Equal("Healthy", overview.OverallHealthStatus);
        Assert.Equal(0, overview.TotalExceptions);
        Assert.Equal(0, overview.CriticalCount);
        Assert.Equal(0, overview.HighCount);
        Assert.Equal(0, overview.WarningCount);
        Assert.Equal(0, overview.AffectedParcelCount);
        Assert.Equal(0, overview.AffectedTruckCount);
        Assert.Equal(0, overview.AffectedLoadingPlanCount);
        Assert.Empty(overview.MostAffectedAreas);
        Assert.NotEmpty(overview.RecommendedPriorities);
    }

    [Fact]
    public async Task GetOverview_MultipleSeverities_ReturnsAggregatedSummaryAndBrief()
    {
        await using var db = CreateInMemoryDb();
        await SeedMultiSeverityScenarioAsync(db);
        var controller = CreateController(db);

        var actionResult = await controller.GetOverview(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
        var overview = Assert.IsType<ControlTowerOverviewResponse>(ok.Value);
        Assert.Equal("Critical", overview.OverallHealthStatus);
        Assert.Equal(3, overview.TotalExceptions);
        Assert.Equal(1, overview.CriticalCount);
        Assert.Equal(1, overview.HighCount);
        Assert.Equal(1, overview.WarningCount);
        Assert.Equal(2, overview.AffectedParcelCount);
        Assert.Equal(1, overview.AffectedTruckCount);
        Assert.NotEmpty(overview.MostAffectedAreas);
        Assert.NotEmpty(overview.RecommendedPriorities);
    }

    [Fact]
    public async Task GetExceptions_NoFilters_ReturnsAllOrderedBySeverity()
    {
        await using var db = CreateInMemoryDb();
        await SeedMultiSeverityScenarioAsync(db);
        var controller = CreateController(db);

        var actionResult = await controller.GetExceptions(ct: CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
        var items = Assert.IsType<List<ControlTowerExceptionDto>>(ok.Value);
        Assert.Equal(3, items.Count);
        Assert.Equal(ControlTowerSeverity.Critical, items[0].Severity);
        Assert.Equal(ControlTowerSeverity.High, items[1].Severity);
        Assert.Equal(ControlTowerSeverity.Warning, items[2].Severity);
    }

    [Fact]
    public async Task GetExceptions_FiltersBySeverityCategoryEntityTypeAndCombined()
    {
        await using var db = CreateInMemoryDb();
        await SeedMultiSeverityScenarioAsync(db);
        var controller = CreateController(db);

        // Severity filter
        var sevOk = Assert.IsType<OkObjectResult>((await controller.GetExceptions(severity: ControlTowerSeverity.High)).Result);
        var sevItems = Assert.IsType<List<ControlTowerExceptionDto>>(sevOk.Value);
        Assert.Single(sevItems);
        Assert.Equal(ControlTowerAnalyzerService.RuleCodes.TruckMaintenanceConflict, sevItems[0].RuleCode);

        // Category filter (case-insensitive)
        var catOk = Assert.IsType<OkObjectResult>((await controller.GetExceptions(category: "conveyor vision")).Result);
        var catItems = Assert.IsType<List<ControlTowerExceptionDto>>(catOk.Value);
        Assert.Single(catItems);
        Assert.Equal("API-PEND-1", catItems[0].EntityDisplayName);

        // EntityType filter (case-insensitive)
        var etOk = Assert.IsType<OkObjectResult>((await controller.GetExceptions(entityType: "parcel")).Result);
        var etItems = Assert.IsType<List<ControlTowerExceptionDto>>(etOk.Value);
        Assert.Equal(2, etItems.Count);

        // Combined filters
        var combOk = Assert.IsType<OkObjectResult>((await controller.GetExceptions(
            severity: ControlTowerSeverity.Critical,
            category: "Parcel Operations",
            entityType: "Parcel")).Result);
        var combItems = Assert.IsType<List<ControlTowerExceptionDto>>(combOk.Value);
        Assert.Single(combItems);
        Assert.Equal("API-EX-1", combItems[0].EntityDisplayName);

        // Combined filters with no match
        var emptyOk = Assert.IsType<OkObjectResult>((await controller.GetExceptions(
            severity: ControlTowerSeverity.Critical,
            entityType: "LoadingPlan")).Result);
        Assert.Empty(Assert.IsType<List<ControlTowerExceptionDto>>(emptyOk.Value));
    }

    [Fact]
    public async Task GetExceptionById_FoundAndNotFound_ReturnsExpectedStatusAndDto()
    {
        await using var db = CreateInMemoryDb();
        await SeedMultiSeverityScenarioAsync(db);
        var controller = CreateController(db);

        var allOk = Assert.IsType<OkObjectResult>((await controller.GetExceptions()).Result);
        var all = Assert.IsType<List<ControlTowerExceptionDto>>(allOk.Value);
        var first = all[0];

        // Found (with URL-encoded colon id)
        var encodedId = Uri.EscapeDataString(first.Id);
        var foundOk = Assert.IsType<OkObjectResult>((await controller.GetExceptionById(encodedId)).Result);
        var found = Assert.IsType<ControlTowerExceptionDto>(foundOk.Value);
        Assert.Equal(first.Id, found.Id);
        Assert.Equal(first.RuleCode, found.RuleCode);

        // Not found
        var notFound = Assert.IsType<NotFoundObjectResult>(
            (await controller.GetExceptionById("NONEXISTENT:Parcel:" + Guid.NewGuid())).Result);
        var problem = Assert.IsType<ProblemDetails>(notFound.Value);
        Assert.Equal(404, problem.Status);
    }

    [Fact]
    public async Task ControlTowerResponses_SerializeWithApiJsonOptions()
    {
        await using var db = CreateInMemoryDb();
        await SeedMultiSeverityScenarioAsync(db);
        var controller = CreateController(db);

        var ok = Assert.IsType<OkObjectResult>((await controller.GetExceptions(severity: ControlTowerSeverity.Critical)).Result);
        var item = Assert.Single(Assert.IsType<List<ControlTowerExceptionDto>>(ok.Value));

        var jsonOpts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        jsonOpts.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));

        var json = JsonSerializer.Serialize(item, jsonOpts);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("PARCEL_EXCEPTION", root.GetProperty("ruleCode").GetString());
        Assert.Equal("Critical", root.GetProperty("severity").GetString());
        Assert.Equal("Parcel Operations", root.GetProperty("category").GetString());
        Assert.Equal("Parcel", root.GetProperty("entityType").GetString());
        Assert.Equal("API-EX-1", root.GetProperty("entityDisplayName").GetString());
        Assert.True(root.TryGetProperty("entityId", out _));
        Assert.True(root.TryGetProperty("summary", out _));
        Assert.True(root.TryGetProperty("rootCause", out _));
        Assert.True(root.TryGetProperty("impactAssessment", out _));
        Assert.True(root.GetProperty("recommendedActions").GetArrayLength() > 0);
        Assert.True(root.TryGetProperty("detectedAtUtc", out _));
        Assert.Equal("Parcel Management", root.GetProperty("relatedModule").GetString());
        Assert.Equal("/parcels", root.GetProperty("relatedRoute").GetString());
    }
}
