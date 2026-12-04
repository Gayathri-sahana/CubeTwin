using System.Net;
using System.Text;
using System.Text.Json;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CubeTwin.Api.Tests;

public class ControlTowerPhase6CTests
{
    private sealed class MockHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }

    private static HttpResponseMessage WrapGeminiCandidate(string innerJson)
    {
        var envelope = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new { content = new { parts = new[] { new { text = innerJson } } } }
            }
        });
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(envelope, Encoding.UTF8, "application/json")
        };
    }

    private static (ControlTowerAnalysisResult Analysis, ControlTowerOperationalBriefDto Brief, ControlTowerOperationalSnapshot Snapshot) BuildSampleData()
    {
        var truckId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var parcelId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var exId = $"PARCEL_EXCEPTION:Parcel:{parcelId}";

        var truck = new Truck
        {
            Id = truckId,
            TruckCode = "TRK-104",
            RegistrationNumber = "TN01AB1234",
            TruckType = "Box Truck",
            Length = 7m,
            Width = 2.5m,
            Height = 2.8m,
            MaxWeightCapacity = 100m,
            Status = TruckStatus.Available
        };
        var parcel = new Parcel
        {
            Id = parcelId,
            TrackingNumber = "EX-6C-1",
            Destination = "Mumbai",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 15m,
            VolumeM3 = 0.024m,
            Status = ParcelStatus.Exception,
            MeasurementStatus = MeasurementStatus.VERIFIED,
            TruckId = null,
            CreatedAtUtc = DateTime.UtcNow.AddHours(-2),
            UpdatedAtUtc = DateTime.UtcNow.AddHours(-1)
        };

        var analysis = new ControlTowerAnalysisResult
        {
            Summary = new ControlTowerSummaryDto
            {
                TotalExceptions = 1,
                CriticalCount = 1,
                AffectedParcelCount = 1,
                AnalyzedAtUtc = DateTime.UtcNow
            },
            Exceptions =
            [
                new ControlTowerExceptionDto
                {
                    Id = exId,
                    RuleCode = ControlTowerAnalyzerService.RuleCodes.ParcelException,
                    Severity = ControlTowerSeverity.Critical,
                    Category = "Parcel Operations",
                    EntityType = "Parcel",
                    EntityId = parcelId,
                    EntityDisplayName = "EX-6C-1",
                    Summary = "Parcel EX-6C-1 is flagged with Exception status.",
                    RootCause = "Parcel operational status is set to Exception.",
                    ImpactAssessment = "Confirmed fact: Parcel EX-6C-1 is marked Exception. Potential impact: blocked from loading.",
                    RecommendedAction = "Inspect parcel in Parcel Management.",
                    RecommendedActions =
                    [
                        new ControlTowerActionDto
                        {
                            Title = "Inspect parcel",
                            Description = "Open Parcel Management to review EX-6C-1.",
                            Route = "/parcels",
                            IsAdvisory = true
                        }
                    ],
                    DetectedAtUtc = DateTime.UtcNow,
                    RelatedModule = "Parcel Management",
                    RelatedRoute = "/parcels"
                }
            ]
        };

        var brief = new ControlTowerOperationalBriefService().GenerateBrief(analysis);
        var snapshot = new ControlTowerOperationalSnapshot([parcel], [truck], []);
        return (analysis, brief, snapshot);
    }

    private static GeminiControlTowerProvider CreateProvider(
        MockHttpMessageHandler handler,
        bool enabled = true,
        int timeoutSeconds = 5)
    {
        return new GeminiControlTowerProvider(
            new HttpClient(handler),
            Options.Create(new ControlTowerLlmOptions
            {
                Enabled = enabled,
                Provider = "Gemini",
                Model = "gemini-3.5-flash-lite",
                ApiKey = enabled ? "test-key" : "",
                TimeoutSeconds = timeoutSeconds
            }),
            new ControlTowerContextBuilder(),
            new ControlTowerLlmValidator(),
            NullLogger<GeminiControlTowerProvider>.Instance,
            new ControlTowerLlmCache());
    }

    [Fact]
    public async Task ExplainExceptionAsync_ValidGeminiResponse_ReturnsGroundedExplanation()
    {
        var (analysis, _, snapshot) = BuildSampleData();
        var ex = analysis.Exceptions[0];

        var validJson = JsonSerializer.Serialize(new
        {
            exceptionId = ex.Id,
            ruleCode = ex.RuleCode,
            entityId = ex.EntityId.ToString(),
            urgency = "Critical",
            confirmedFacts = new[] { "Parcel EX-6C-1 has Exception status." },
            potentialImpacts = new[] { "Parcel may be blocked from sorting." },
            rootCauseAnalysis = "Parcel EX-6C-1 is flagged with Exception status.",
            operationalImpact = "Cannot be loaded while Exception status persists.",
            recommendedResolution = new[] { "Inspect EX-6C-1 in Parcel Management." }
        });

        var provider = CreateProvider(new MockHttpMessageHandler((_, _) =>
            Task.FromResult(WrapGeminiCandidate(validJson))));

        var result = await provider.ExplainExceptionAsync(ex, analysis, snapshot);

        Assert.True(result.IsLlmGenerated);
        Assert.Equal("Gemini", result.Provider);
        Assert.Equal(ex.Id, result.ExceptionId);
        Assert.Equal("Critical", result.Urgency);
        Assert.Single(result.ConfirmedFacts);
    }

    [Fact]
    public async Task ExplainExceptionAsync_TimeoutOrInvalidResponse_FallsBackToDeterministic()
    {
        var (analysis, _, snapshot) = BuildSampleData();
        var ex = analysis.Exceptions[0];

        var timeoutProvider = CreateProvider(
            new MockHttpMessageHandler(async (_, ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }),
            timeoutSeconds: 1);

        var result = await timeoutProvider.ExplainExceptionAsync(ex, analysis, snapshot);

        Assert.False(result.IsLlmGenerated);
        Assert.Equal("Deterministic", result.Provider);
        Assert.Equal(ex.Id, result.ExceptionId);
        Assert.NotEmpty(result.RootCauseAnalysis);
    }

    [Fact]
    public async Task AskAsync_ValidResponseAndHallucinationFallback_WorkSafely()
    {
        var (analysis, brief, snapshot) = BuildSampleData();
        var ex = analysis.Exceptions[0];

        var validAsk = JsonSerializer.Serialize(new
        {
            answer = "1 parcel (EX-6C-1) has Exception status; TRK-104 is Available with 100 kg capacity.",
            supportingFacts = new[] { "TRK-104 has 100 kg max capacity." },
            unavailableDataNotes = new[] { "Delivery ETA is not tracked in the database." },
            referencedExceptionIds = new[] { ex.Id },
            referencedEntityIds = new[] { ex.EntityId.ToString() },
            suggestedRoutes = new[] { "/parcels", "/trucks" }
        });

        var validProvider = CreateProvider(new MockHttpMessageHandler((_, _) =>
            Task.FromResult(WrapGeminiCandidate(validAsk))));
        var okRes = await validProvider.AskAsync("What needs attention?", null, analysis, brief, snapshot);

        Assert.True(okRes.IsLlmGenerated);
        Assert.Contains("EX-6C-1", okRes.Answer);
        Assert.Single(okRes.UnavailableDataNotes);

        // Hallucinated entity ID -> falls back cleanly to Deterministic
        var badAsk = JsonSerializer.Serialize(new
        {
            answer = "Fake answer.",
            supportingFacts = Array.Empty<string>(),
            unavailableDataNotes = Array.Empty<string>(),
            referencedExceptionIds = Array.Empty<string>(),
            referencedEntityIds = new[] { "99999999-9999-9999-9999-999999999999" },
            suggestedRoutes = new[] { "/parcels" }
        });

        var badProvider = CreateProvider(new MockHttpMessageHandler((_, _) =>
            Task.FromResult(WrapGeminiCandidate(badAsk))));
        var fallbackRes = await badProvider.AskAsync("What needs attention?", null, analysis, brief, snapshot);

        Assert.False(fallbackRes.IsLlmGenerated);
        Assert.Equal("Deterministic", fallbackRes.Provider);
        Assert.Contains("1 parcel", fallbackRes.Answer);
    }

    [Fact]
    public async Task GenerateRecommendationsAsync_ValidAndInvalidRouteFallback_WorkSafely()
    {
        var (analysis, brief, snapshot) = BuildSampleData();
        var ex = analysis.Exceptions[0];

        var validRecs = JsonSerializer.Serialize(new
        {
            urgentRecommendations = new[]
            {
                new
                {
                    id = "REC-1",
                    priorityTier = "Urgent",
                    title = "Resolve EX-6C-1 exception",
                    rationale = "Parcel EX-6C-1 has Exception status.",
                    actionableSteps = new[] { "Review EX-6C-1 in Parcel Management." },
                    affectedEntityIds = new[] { ex.EntityId.ToString() },
                    affectedEntities = new[] { "EX-6C-1" },
                    relevantExceptionIds = new[] { ex.Id },
                    targetModule = "Parcel Management",
                    targetRoute = "/parcels"
                }
            },
            optimizationSuggestions = Array.Empty<object>()
        });

        var validProvider = CreateProvider(new MockHttpMessageHandler((_, _) =>
            Task.FromResult(WrapGeminiCandidate(validRecs))));
        var res = await validProvider.GenerateRecommendationsAsync(analysis, brief, snapshot);

        Assert.True(res.IsLlmGenerated);
        Assert.Single(res.UrgentRecommendations);
        Assert.True(res.UrgentRecommendations[0].IsAdvisory);

        // Invalid route -> rejected, deterministic fallback returned
        var badRecs = JsonSerializer.Serialize(new
        {
            urgentRecommendations = new[]
            {
                new
                {
                    id = "REC-BAD",
                    priorityTier = "Urgent",
                    title = "Bad route",
                    rationale = "Invalid route test.",
                    actionableSteps = new[] { "Step 1" },
                    affectedEntityIds = new[] { ex.EntityId.ToString() },
                    affectedEntities = new[] { "EX-6C-1" },
                    relevantExceptionIds = new[] { ex.Id },
                    targetModule = "Unknown",
                    targetRoute = "https://evil.example.com"
                }
            },
            optimizationSuggestions = Array.Empty<object>()
        });

        var badProvider = CreateProvider(new MockHttpMessageHandler((_, _) =>
            Task.FromResult(WrapGeminiCandidate(badRecs))));
        var fallback = await badProvider.GenerateRecommendationsAsync(analysis, brief, snapshot);

        Assert.False(fallback.IsLlmGenerated);
        Assert.Equal("Deterministic", fallback.Provider);
        Assert.Single(fallback.UrgentRecommendations);
    }

    [Fact]
    public async Task ControlTowerController_Phase6CEndpoints_ReturnExpectedResults()
    {
        var dbOpts = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new CubeTwinDbContext(dbOpts);

        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CTRL-6C-1",
            Destination = "Mumbai",
            Weight = 10m,
            Status = ParcelStatus.Exception,
            MeasurementStatus = MeasurementStatus.MANUAL,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.Parcels.Add(parcel);
        await db.SaveChangesAsync();

        var provider = CreateProvider(new MockHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError))), enabled: false);

        var controller = new ControlTowerController(
            new ControlTowerAnalyzerService(db, Options.Create(new ControlTowerOptions())),
            new ControlTowerOperationalBriefService(),
            provider);

        var exId = Uri.EscapeDataString($"PARCEL_EXCEPTION:Parcel:{parcel.Id}");
        var explainOk = Assert.IsType<OkObjectResult>((await controller.ExplainException(exId)).Result);
        Assert.IsType<ControlTowerExplainExceptionResponse>(explainOk.Value);

        var missingExplain = await controller.ExplainException("NONEXISTENT:Parcel:" + Guid.NewGuid());
        Assert.IsType<NotFoundObjectResult>(missingExplain.Result);

        var askOk = Assert.IsType<OkObjectResult>((await controller.Ask(new ControlTowerAskRequest { Question = "Any issues?" })).Result);
        Assert.IsType<ControlTowerAskResponse>(askOk.Value);

        var recsOk = Assert.IsType<OkObjectResult>((await controller.GetRecommendations()).Result);
        var recs = Assert.IsType<ControlTowerRecommendationsResponse>(recsOk.Value);
        Assert.Single(recs.UrgentRecommendations);
    }
}
