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

public class ControlTowerGeminiTests
{
    private sealed class MockHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastRequest = request;
            return handler(request, cancellationToken);
        }
    }

    private static (ControlTowerAnalysisResult Analysis, ControlTowerOperationalBriefDto Brief) BuildSampleContext()
    {
        var exId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var analysis = new ControlTowerAnalysisResult
        {
            Summary = new ControlTowerSummaryDto
            {
                TotalExceptions = 1,
                CriticalCount = 1,
                AffectedTruckCount = 1,
                AnalyzedAtUtc = new DateTime(2026, 12, 4, 15, 0, 0, DateTimeKind.Utc)
            },
            Exceptions =
            [
                new ControlTowerExceptionDto
                {
                    Id = $"TRUCK_CAPACITY_RISK:Truck:{exId}",
                    RuleCode = ControlTowerAnalyzerService.RuleCodes.TruckCapacityRisk,
                    Severity = ControlTowerSeverity.Critical,
                    Category = "Fleet & Capacity",
                    EntityType = "Truck",
                    EntityId = exId,
                    EntityDisplayName = "TRK-104",
                    Summary = "Truck TRK-104 is over weight capacity (120 / 100 kg).",
                    RootCause = "Assigned parcel weight (120 kg) exceeds MaxWeightCapacity (100 kg).",
                    ImpactAssessment = "Confirmed fact: exceeds 100 kg limit. Potential impact: blocks loading.",
                    RecommendedAction = "Reassign excess parcels.",
                    DetectedAtUtc = new DateTime(2026, 12, 4, 15, 0, 0, DateTimeKind.Utc),
                    RelatedModule = "Truck Management",
                    RelatedRoute = "/trucks"
                }
            ]
        };

        var brief = new ControlTowerOperationalBriefService().GenerateBrief(analysis);
        return (analysis, brief);
    }

    private static GeminiControlTowerProvider CreateProvider(
        MockHttpMessageHandler handler,
        ControlTowerLlmOptions? options = null)
    {
        var opts = options ?? new ControlTowerLlmOptions
        {
            Enabled = true,
            Provider = "Gemini",
            Model = "gemini-2.5-flash",
            ApiKey = "test-key-never-logged",
            TimeoutSeconds = 5
        };

        return new GeminiControlTowerProvider(
            new HttpClient(handler),
            Options.Create(opts),
            new ControlTowerContextBuilder(),
            new ControlTowerLlmValidator(),
            NullLogger<GeminiControlTowerProvider>.Instance);
    }

    private static HttpResponseMessage WrapGeminiCandidate(string innerJson)
    {
        var envelope = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[] { new { text = innerJson } }
                    }
                }
            }
        });
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(envelope, Encoding.UTF8, "application/json")
        };
    }

    [Fact]
    public async Task GenerateInsight_ValidGeminiResponse_SucceedsAndSendsStructuredSchema()
    {
        var (analysis, brief) = BuildSampleContext();
        var ex = analysis.Exceptions[0];

        var validInnerJson = JsonSerializer.Serialize(new
        {
            executiveSummary = "1 critical capacity exception detected on TRK-104 (120 kg vs 100 kg limit).",
            keyInsights = new[] { "TRK-104 is carrying 120 kg against a 100 kg maximum capacity." },
            commonBottlenecks = new[] { "Fleet & Capacity overload on TRK-104." },
            recommendedActions = new[] { "Review TRK-104 in Truck Management and redistribute parcels." },
            referencedExceptions = new[]
            {
                new
                {
                    exceptionId = ex.Id,
                    ruleCode = ex.RuleCode,
                    entityId = ex.EntityId.ToString()
                }
            }
        });

        string? capturedBody = null;
        var handler = new MockHttpMessageHandler(async (req, _) =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync();
            return WrapGeminiCandidate(validInnerJson);
        });

        var provider = CreateProvider(handler);
        var insight = await provider.GenerateInsightAsync(analysis, brief);

        Assert.NotNull(insight);
        Assert.True(insight.IsLlmGenerated);
        Assert.Equal("Gemini", insight.Provider);
        Assert.Equal("gemini-2.5-flash", insight.Model);
        Assert.Single(insight.ReferencedExceptions);
        Assert.Equal(ex.Id, insight.ReferencedExceptions[0].ExceptionId);
        Assert.NotNull(handler.LastRequest);
        Assert.True(handler.LastRequest.Headers.Contains("x-goog-api-key"));
        Assert.Contains("responseSchema", capturedBody!);
        Assert.Contains("application/json", capturedBody);
    }

    [Fact]
    public async Task GenerateInsight_InvalidJson_ReturnsNullFallback()
    {
        var (analysis, brief) = BuildSampleContext();
        var handler = new MockHttpMessageHandler((_, _) =>
            Task.FromResult(WrapGeminiCandidate("{not-valid-json")));

        var insight = await CreateProvider(handler).GenerateInsightAsync(analysis, brief);
        Assert.Null(insight);
    }

    [Fact]
    public async Task GenerateInsight_HallucinatedExceptionId_RejectedByValidator()
    {
        var (analysis, brief) = BuildSampleContext();
        var hallucinated = JsonSerializer.Serialize(new
        {
            executiveSummary = "1 critical issue detected.",
            keyInsights = new[] { "Insight" },
            commonBottlenecks = new[] { "Bottleneck" },
            recommendedActions = new[] { "Review trucks" },
            referencedExceptions = new[]
            {
                new
                {
                    exceptionId = "FAKE_RULE:Truck:99999999-9999-9999-9999-999999999999",
                    ruleCode = "FAKE_RULE",
                    entityId = "99999999-9999-9999-9999-999999999999"
                }
            }
        });

        var handler = new MockHttpMessageHandler((_, _) =>
            Task.FromResult(WrapGeminiCandidate(hallucinated)));

        var insight = await CreateProvider(handler).GenerateInsightAsync(analysis, brief);
        Assert.Null(insight);
    }

    [Fact]
    public async Task GenerateInsight_UnsupportedNumericClaim_RejectedByValidator()
    {
        var (analysis, brief) = BuildSampleContext();
        var ex = analysis.Exceptions[0];
        var badNumbers = JsonSerializer.Serialize(new
        {
            executiveSummary = "TRK-104 is overloaded by 999 kg across 42 parcels.", // 999 and 42 not in context
            keyInsights = new[] { "Insight" },
            commonBottlenecks = new[] { "Bottleneck" },
            recommendedActions = new[] { "Review trucks" },
            referencedExceptions = new[]
            {
                new { exceptionId = ex.Id, ruleCode = ex.RuleCode, entityId = ex.EntityId.ToString() }
            }
        });

        var handler = new MockHttpMessageHandler((_, _) =>
            Task.FromResult(WrapGeminiCandidate(badNumbers)));

        var insight = await CreateProvider(handler).GenerateInsightAsync(analysis, brief);
        Assert.Null(insight);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task GenerateInsight_HttpErrors_ReturnNullGracefully(HttpStatusCode statusCode)
    {
        var (analysis, brief) = BuildSampleContext();
        var handler = new MockHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(statusCode)));

        var insight = await CreateProvider(handler).GenerateInsightAsync(analysis, brief);
        Assert.Null(insight);
    }

    [Fact]
    public async Task GenerateInsight_Http503And429_RetriesAndRecovers()
    {
        var (analysis, brief) = BuildSampleContext();
        var ex = analysis.Exceptions[0];
        var validInnerJson = JsonSerializer.Serialize(new
        {
            executiveSummary = "1 critical capacity exception on TRK-104 (120 / 100 kg).",
            keyInsights = new[] { "TRK-104 exceeds 100 kg capacity." },
            commonBottlenecks = new[] { "Fleet & Capacity" },
            recommendedActions = new[] { "Review TRK-104 in Truck Management." },
            referencedExceptions = new[]
            {
                new { exceptionId = ex.Id, ruleCode = ex.RuleCode, entityId = ex.EntityId.ToString() }
            }
        });

        var calls = 0;
        var handler = new MockHttpMessageHandler((_, _) =>
        {
            calls++;
            if (calls == 1)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            if (calls == 2)
            {
                var r429 = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                r429.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMilliseconds(50));
                return Task.FromResult(r429);
            }
            return Task.FromResult(WrapGeminiCandidate(validInnerJson));
        });

        var insight = await CreateProvider(handler).GenerateInsightAsync(analysis, brief);

        Assert.NotNull(insight);
        Assert.Equal(3, handler.CallCount);
        Assert.True(insight.IsLlmGenerated);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task GenerateInsight_Permanent4xx_DoesNotRetryAndReturnsNull(HttpStatusCode statusCode)
    {
        var (analysis, brief) = BuildSampleContext();
        var handler = new MockHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(statusCode)));

        var insight = await CreateProvider(handler).GenerateInsightAsync(analysis, brief);

        Assert.Null(insight);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GenerateInsight_SkipsThinkingPart_AndDeduplicatesConcurrentRequests()
    {
        var (analysis, brief) = BuildSampleContext();
        var ex = analysis.Exceptions[0];
        var validInnerJson = JsonSerializer.Serialize(new
        {
            executiveSummary = "1 critical capacity exception on TRK-104 (120 / 100 kg).",
            keyInsights = new[] { "TRK-104 exceeds 100 kg capacity." },
            commonBottlenecks = new[] { "Fleet & Capacity" },
            recommendedActions = new[] { "Review TRK-104 in Truck Management." },
            referencedExceptions = new[]
            {
                new { exceptionId = ex.Id, ruleCode = ex.RuleCode, entityId = ex.EntityId.ToString() }
            }
        });

        var envelopeWithThought = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new object[]
                        {
                            new { thought = true, text = "internal reasoning with 9999" },
                            new { text = validInnerJson }
                        }
                    }
                }
            }
        });

        var handler = new MockHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(80, ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(envelopeWithThought, Encoding.UTF8, "application/json")
            };
        });

        var provider = CreateProvider(handler);
        var results = await Task.WhenAll(
            provider.GenerateInsightAsync(analysis, brief),
            provider.GenerateInsightAsync(analysis, brief));

        Assert.All(results, r => Assert.NotNull(r));
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GenerateInsight_Timeout_ReturnsNullGracefully()
    {
        var (analysis, brief) = BuildSampleContext();
        var handler = new MockHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var provider = CreateProvider(handler, new ControlTowerLlmOptions
        {
            Enabled = true,
            Provider = "Gemini",
            Model = "gemini-2.5-flash",
            ApiKey = "test-key",
            TimeoutSeconds = 1
        });

        var insight = await provider.GenerateInsightAsync(analysis, brief);
        Assert.Null(insight);
    }

    [Fact]
    public async Task GenerateInsight_MissingApiKeyOrDisabled_SkipsHttpAndReturnsNull()
    {
        var (analysis, brief) = BuildSampleContext();
        var handler = new MockHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("HTTP should not be called"));

        var missingKey = CreateProvider(handler, new ControlTowerLlmOptions
        {
            Enabled = true,
            Provider = "Gemini",
            ApiKey = ""
        });
        Assert.Null(await missingKey.GenerateInsightAsync(analysis, brief));

        var disabled = CreateProvider(handler, new ControlTowerLlmOptions
        {
            Enabled = false,
            Provider = "Gemini",
            ApiKey = "some-key"
        });
        Assert.Null(await disabled.GenerateInsightAsync(analysis, brief));
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task ControlTowerController_FallsBackToDeterministicBriefWhenLlmFails()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new CubeTwinDbContext(options);

        db.Parcels.Add(new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "FALLBACK-1",
            Destination = "Mumbai",
            Weight = 10m,
            Status = ParcelStatus.Exception,
            MeasurementStatus = MeasurementStatus.MANUAL,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var failingHandler = new MockHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        var llmProvider = CreateProvider(failingHandler);

        var controller = new ControlTowerController(
            new ControlTowerAnalyzerService(db, Options.Create(new ControlTowerOptions())),
            new ControlTowerOperationalBriefService(),
            llmProvider);

        var ok = Assert.IsType<OkObjectResult>((await controller.GetOverview(CancellationToken.None)).Result);
        var overview = Assert.IsType<ControlTowerOverviewResponse>(ok.Value);

        Assert.Equal("Critical", overview.OverallHealthStatus);
        Assert.Equal(1, overview.TotalExceptions);
        Assert.NotEmpty(overview.OperationalBrief.HealthSummary);
        Assert.Null(overview.LlmInsight);
    }
}
