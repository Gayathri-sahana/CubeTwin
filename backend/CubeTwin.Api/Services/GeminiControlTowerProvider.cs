using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CubeTwin.Api.DTOs;
using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Services;

public interface ILlmControlTowerProvider
{
    Task<ControlTowerLlmInsightDto?> GenerateInsightAsync(
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalBriefDto brief,
        CancellationToken ct = default);

    Task<ControlTowerExplainExceptionResponse> ExplainExceptionAsync(
        ControlTowerExceptionDto exception,
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalSnapshot? snapshot = null,
        CancellationToken ct = default);

    Task<ControlTowerAskResponse> AskAsync(
        string question,
        IReadOnlyList<ControlTowerConversationMessageDto>? history,
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalBriefDto brief,
        ControlTowerOperationalSnapshot? snapshot = null,
        CancellationToken ct = default);

    Task<ControlTowerRecommendationsResponse> GenerateRecommendationsAsync(
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalBriefDto brief,
        ControlTowerOperationalSnapshot? snapshot = null,
        CancellationToken ct = default);
}

public sealed class ControlTowerLlmCache
{
    public ConcurrentDictionary<string, Task<string?>> InFlightRaw { get; } = new();
    public ConcurrentDictionary<string, (string RawJson, DateTime ExpiresAtUtc)> RawEntries { get; } = new();
}

/// <summary>
/// Gemini REST client for AI Control Tower insights, exception explanation,
/// conversational Q&amp;A, and context-aware recommendations.
/// Uses bounded retries on 503/429, in-flight deduplication, short-lived caching,
/// strict validation, and deterministic fallbacks.
/// </summary>
public class GeminiControlTowerProvider : ILlmControlTowerProvider
{
    private const int MaxTransientRetries = 2;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly ControlTowerLlmOptions _options;
    private readonly ControlTowerContextBuilder _contextBuilder;
    private readonly ControlTowerLlmValidator _validator;
    private readonly ILogger<GeminiControlTowerProvider> _logger;
    private readonly ControlTowerLlmCache _cache;

    public GeminiControlTowerProvider(
        HttpClient http,
        IOptions<ControlTowerLlmOptions> options,
        ControlTowerContextBuilder contextBuilder,
        ControlTowerLlmValidator validator,
        ILogger<GeminiControlTowerProvider> logger,
        ControlTowerLlmCache? cache = null)
    {
        _http = http;
        _options = options.Value;
        _contextBuilder = contextBuilder;
        _validator = validator;
        _logger = logger;
        _cache = cache ?? new ControlTowerLlmCache();
    }

    public async Task<ControlTowerLlmInsightDto?> GenerateInsightAsync(
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalBriefDto brief,
        CancellationToken ct = default)
    {
        if (!IsConfigured(out var model))
            return null;

        var contextJson = _contextBuilder.BuildCompactJsonContext(analysis, brief);
        var prompt =
            "You are the StackSync AI Control Tower analyst. Analyze ONLY the supplied JSON operational facts. " +
            "Explain relationships between detected exceptions, identify common bottlenecks, and give concise management-level insights, operational impact, and advisory-only recommended actions. " +
            "Strict rules: NEVER invent measurements, dates, capacity values, parcel states, truck info, or numbers not present in the JSON. " +
            "NEVER claim any action was already executed. Every item in referencedExceptions must copy the exact exceptionId, ruleCode, and entityId from the supplied JSON.\n\n" +
            $"OPERATIONAL_CONTEXT_JSON:\n{contextJson}";

        var raw = await ExecuteStructuredPromptAsync("overview", model, prompt, OverviewSchema(), useCache: true, ct);
        if (raw is null) return null;

        var validation = _validator.Validate(raw, analysis, brief, "Gemini", model);
        if (!validation.IsValid || validation.Insight is null)
        {
            _logger.LogWarning("Gemini overview response rejected by validator: {Reason}", validation.RejectionReason);
            return null;
        }

        return validation.Insight;
    }

    public async Task<ControlTowerExplainExceptionResponse> ExplainExceptionAsync(
        ControlTowerExceptionDto exception,
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalSnapshot? snapshot = null,
        CancellationToken ct = default)
    {
        if (!IsConfigured(out var model))
            return BuildDeterministicExplanation(exception);

        var contextJson = _contextBuilder.BuildSingleExceptionContext(exception, analysis, snapshot);
        var prompt =
            "You are the StackSync AI Control Tower specialist. Explain the target exception using ONLY the supplied JSON facts. " +
            "Clearly separate confirmedFacts from potentialImpacts, explain rootCauseAnalysis and operationalImpact, set urgency (Critical, High, Medium, or Low), and provide advisory-only recommendedResolution steps. " +
            "Strict rules: copy exact exceptionId, ruleCode, and entityId from targetException. NEVER invent numbers, dates, or executed actions.\n\n" +
            $"EXCEPTION_CONTEXT_JSON:\n{contextJson}";

        var raw = await ExecuteStructuredPromptAsync($"explain:{exception.Id}", model, prompt, ExplainSchema(), useCache: true, ct);
        if (raw is null)
            return BuildDeterministicExplanation(exception);

        var validation = _validator.ValidateExceptionExplanation(raw, exception, contextJson, "Gemini", model);
        if (!validation.IsValid || validation.Value is null)
        {
            _logger.LogWarning("Gemini exception explanation rejected by validator: {Reason}", validation.RejectionReason);
            return BuildDeterministicExplanation(exception);
        }

        return validation.Value;
    }

    public async Task<ControlTowerAskResponse> AskAsync(
        string question,
        IReadOnlyList<ControlTowerConversationMessageDto>? history,
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalBriefDto brief,
        ControlTowerOperationalSnapshot? snapshot = null,
        CancellationToken ct = default)
    {
        if (!IsConfigured(out var model))
            return BuildDeterministicAskFallback(question, analysis, brief, snapshot);

        var contextJson = _contextBuilder.BuildCompactJsonContext(analysis, brief, snapshot);
        var historyText = history is { Count: > 0 }
            ? string.Join("\n", history.TakeLast(6).Select(m => $"{m.Role}: {m.Content}"))
            : "None";

        var prompt =
            "You are the StackSync AI Control Tower assistant. Answer the user's question using ONLY the supplied OPERATIONAL_CONTEXT_JSON. " +
            "If the requested data is not available in the JSON (such as historical status transitions, delivery ETAs, or missing fields), explicitly state what is unavailable in unavailableDataNotes and in your answer. " +
            "NEVER invent numbers, IDs, or operational facts. NEVER claim to have modified parcels, trucks, or loading plans. " +
            "Include supportingFacts, valid referencedExceptionIds, valid referencedEntityIds, and valid StackSync suggestedRoutes (/parcels, /trucks, /load-planner, /conveyor-vision, /control-tower).\n\n" +
            $"CONVERSATION_HISTORY:\n{historyText}\n\n" +
            $"USER_QUESTION:\n{question}\n\n" +
            $"OPERATIONAL_CONTEXT_JSON:\n{contextJson}";

        // Conversational Q&A depends on the user's question and history; do not cache across distinct questions.
        var raw = await ExecuteStructuredPromptAsync("ask", model, prompt, AskSchema(), useCache: false, ct);
        if (raw is null)
            return BuildDeterministicAskFallback(question, analysis, brief, snapshot);

        var validation = _validator.ValidateAskResponse(raw, analysis, snapshot, contextJson, "Gemini", model);
        if (!validation.IsValid || validation.Value is null)
        {
            _logger.LogWarning("Gemini Ask response rejected by validator: {Reason}", validation.RejectionReason);
            return BuildDeterministicAskFallback(question, analysis, brief, snapshot);
        }

        return validation.Value;
    }

    public async Task<ControlTowerRecommendationsResponse> GenerateRecommendationsAsync(
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalBriefDto brief,
        ControlTowerOperationalSnapshot? snapshot = null,
        CancellationToken ct = default)
    {
        if (!IsConfigured(out var model))
            return BuildDeterministicRecommendations(analysis, snapshot);

        var contextJson = _contextBuilder.BuildCompactJsonContext(analysis, brief, snapshot);
        var prompt =
            "You are the StackSync AI Control Tower advisor. Based ONLY on OPERATIONAL_CONTEXT_JSON, generate context-aware advisory recommendations split into urgentRecommendations (Critical/High risks, capacity/maintenance conflicts, unplaced parcels) and optimizationSuggestions (unassigned verified parcels, load consolidation, measurement verification). " +
            "Strict rules: respect existing constraints (do not suggest assigning parcels to Maintenance trucks or exceeding MaxWeightCapacity). " +
            "Every affectedEntityIds and relevantExceptionIds entry MUST match exact IDs from the JSON. Use valid targetRoute values (/parcels, /trucks, /load-planner, /conveyor-vision, /conveyor-vision/verify?id=<guid>, /control-tower). NEVER invent numbers.\n\n" +
            $"OPERATIONAL_CONTEXT_JSON:\n{contextJson}";

        var raw = await ExecuteStructuredPromptAsync("recommendations", model, prompt, RecommendationsSchema(), useCache: true, ct);
        if (raw is null)
            return BuildDeterministicRecommendations(analysis, snapshot);

        var validation = _validator.ValidateRecommendations(raw, analysis, snapshot, contextJson, "Gemini", model);
        if (!validation.IsValid || validation.Value is null)
        {
            _logger.LogWarning("Gemini recommendations rejected by validator: {Reason}", validation.RejectionReason);
            return BuildDeterministicRecommendations(analysis, snapshot);
        }

        return validation.Value;
    }

    private bool IsConfigured(out string model)
    {
        model = string.IsNullOrWhiteSpace(_options.Model) ? "gemini-2.5-flash" : _options.Model.Trim();
        return _options.Enabled
               && !string.IsNullOrWhiteSpace(_options.ApiKey)
               && string.Equals(_options.Provider, "Gemini", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<string?> ExecuteStructuredPromptAsync(
        string operationName,
        string model,
        string prompt,
        object responseSchema,
        bool useCache,
        CancellationToken ct)
    {
        var cacheKey = ComputeKey(operationName, model, prompt);

        if (useCache && _cache.RawEntries.TryGetValue(cacheKey, out var cached) && cached.ExpiresAtUtc > DateTime.UtcNow)
        {
            _logger.LogDebug("Returning cached Gemini {Operation} response for model {Model}", operationName, model);
            return cached.RawJson;
        }

        var task = _cache.InFlightRaw.GetOrAdd(
            cacheKey,
            _ => SendWithRetryAsync(operationName, model, prompt, responseSchema, cacheKey, useCache));

        try
        {
            return await task.WaitAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<string?> SendWithRetryAsync(
        string operationName,
        string model,
        string prompt,
        object responseSchema,
        string cacheKey,
        bool useCache)
    {
        var totalSw = Stopwatch.StartNew();
        try
        {
            var requestBody = new
            {
                contents = new[]
                {
                    new { parts = new[] { new { text = prompt } } }
                },
                generationConfig = new
                {
                    temperature = 0.1,
                    responseMimeType = "application/json",
                    responseSchema
                }
            };

            var serializedBody = JsonSerializer.Serialize(requestBody);
            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";
            var timeout = TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds));

            for (var attempt = 0; attempt <= MaxTransientRetries; attempt++)
            {
                var attemptSw = Stopwatch.StartNew();
                using var cts = new CancellationTokenSource(timeout);

                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, url);
                    req.Headers.Add("x-goog-api-key", _options.ApiKey);
                    req.Content = new StringContent(serializedBody, Encoding.UTF8, "application/json");

                    using var resp = await _http.SendAsync(req, cts.Token);
                    var statusCode = (int)resp.StatusCode;

                    if (resp.IsSuccessStatusCode)
                    {
                        var responseJson = await resp.Content.ReadAsStringAsync(cts.Token);
                        var (textPayload, parseReason) = ExtractCandidateText(responseJson);
                        if (textPayload is null)
                        {
                            _logger.LogWarning(
                                "Gemini {Operation} parsing failed for model {Model} after {DurationMs}ms: {Reason}",
                                operationName,
                                model,
                                attemptSw.ElapsedMilliseconds,
                                parseReason);
                            return null;
                        }

                        _logger.LogInformation(
                            "Gemini {Operation} succeeded for model {Model} with HTTP {StatusCode} in {DurationMs}ms (attempt {Attempt})",
                            operationName,
                            model,
                            statusCode,
                            attemptSw.ElapsedMilliseconds,
                            attempt + 1);

                        if (useCache)
                            _cache.RawEntries[cacheKey] = (textPayload, DateTime.UtcNow.Add(CacheTtl));

                        return textPayload;
                    }

                    var isTransient = resp.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests;
                    _logger.LogWarning(
                        "Gemini {Operation} returned HTTP {StatusCode} for model {Model} in {DurationMs}ms (attempt {Attempt}/{MaxAttempts})",
                        operationName,
                        statusCode,
                        model,
                        attemptSw.ElapsedMilliseconds,
                        attempt + 1,
                        MaxTransientRetries + 1);

                    if (!isTransient || attempt == MaxTransientRetries)
                        return null;

                    await Task.Delay(ComputeRetryDelay(resp, attempt));
                }
                catch (OperationCanceledException)
                {
                    _logger.LogWarning(
                        "Gemini {Operation} timed out after {TimeoutSeconds}s for model {Model} (attempt {Attempt}/{MaxAttempts})",
                        operationName,
                        _options.TimeoutSeconds,
                        model,
                        attempt + 1,
                        MaxTransientRetries + 1);
                    return null;
                }
                catch (HttpRequestException ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Gemini {Operation} HTTP transport error for model {Model} in {DurationMs}ms (attempt {Attempt}/{MaxAttempts})",
                        operationName,
                        model,
                        attemptSw.ElapsedMilliseconds,
                        attempt + 1,
                        MaxTransientRetries + 1);

                    if (attempt == MaxTransientRetries)
                        return null;

                    await Task.Delay(ComputeBackoffWithJitter(attempt));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Unexpected Gemini {Operation} error for model {Model} after {DurationMs}ms.",
                        operationName,
                        model,
                        totalSw.ElapsedMilliseconds);
                    return null;
                }
            }

            return null;
        }
        finally
        {
            _cache.InFlightRaw.TryRemove(cacheKey, out _);
        }
    }

    private static ControlTowerExplainExceptionResponse BuildDeterministicExplanation(ControlTowerExceptionDto ex) => new()
    {
        ExceptionId = ex.Id,
        RuleCode = ex.RuleCode,
        EntityId = ex.EntityId.ToString(),
        EntityDisplayName = ex.EntityDisplayName,
        Urgency = ex.Severity.ToString(),
        ConfirmedFacts = [ex.Summary, ex.RootCause],
        PotentialImpacts = [ex.ImpactAssessment],
        RootCauseAnalysis = ex.RootCause,
        OperationalImpact = ex.ImpactAssessment,
        RecommendedResolution = ex.RecommendedActions.Count > 0
            ? ex.RecommendedActions.Select(a => $"{a.Title}: {a.Description}").ToList()
            : [ex.RecommendedAction],
        Provider = "Deterministic",
        Model = "C#-Analyzer",
        IsLlmGenerated = false,
        GeneratedAtUtc = DateTime.UtcNow
    };

    private static ControlTowerAskResponse BuildDeterministicAskFallback(
        string question,
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalBriefDto brief,
        ControlTowerOperationalSnapshot? snapshot)
    {
        var facts = new List<string> { brief.HealthSummary };
        if (snapshot is not null)
        {
            var availableTrucks = snapshot.Trucks.Count(t => t.Status == Models.TruckStatus.Available);
            facts.Add($"Fleet status: {availableTrucks} of {snapshot.Trucks.Count} truck(s) Available; {snapshot.Parcels.Count} parcel(s) and {snapshot.LoadingPlans.Count} loading plan(s) recorded.");
        }

        foreach (var ex in analysis.Exceptions.Take(5))
            facts.Add($"[{ex.Severity}] {ex.EntityDisplayName}: {ex.Summary}");

        var q = question.Trim();
        var answer =
            $"Deterministic Control Tower summary for \"{q}\": {brief.HealthSummary} " +
            (snapshot is not null
                ? $"There are currently {snapshot.Parcels.Count} parcel(s), {snapshot.Trucks.Count} truck(s), and {snapshot.LoadingPlans.Count} loading plan(s) in Supabase."
                : string.Empty);

        return new ControlTowerAskResponse
        {
            Answer = answer.Trim(),
            SupportingFacts = facts,
            UnavailableDataNotes = ["Gemini conversational synthesis is currently unavailable; showing verified C# Control Tower facts only."],
            ReferencedExceptionIds = analysis.Exceptions.Select(e => e.Id).ToList(),
            ReferencedEntityIds = analysis.Exceptions.Select(e => e.EntityId.ToString()).Distinct().ToList(),
            SuggestedRoutes = analysis.Exceptions.Select(e => e.RelatedRoute).Where(r => !string.IsNullOrWhiteSpace(r)).Distinct().ToList(),
            Provider = "Deterministic",
            Model = "C#-Analyzer",
            IsLlmGenerated = false,
            GeneratedAtUtc = DateTime.UtcNow
        };
    }

    private static ControlTowerRecommendationsResponse BuildDeterministicRecommendations(
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalSnapshot? snapshot)
    {
        var urgent = new List<ControlTowerContextRecommendationDto>();
        var optimization = new List<ControlTowerContextRecommendationDto>();

        foreach (var ex in analysis.Exceptions)
        {
            var primary = ex.RecommendedActions.FirstOrDefault();
            var dto = new ControlTowerContextRecommendationDto
            {
                Id = $"REC:{ex.Id}",
                PriorityTier = ex.Severity is ControlTowerSeverity.Critical or ControlTowerSeverity.High
                    ? "Urgent"
                    : "Optimization",
                Title = primary?.Title ?? ex.RecommendedAction,
                Rationale = $"{ex.Summary} {ex.ImpactAssessment}".Trim(),
                ActionableSteps = ex.RecommendedActions.Count > 0
                    ? ex.RecommendedActions.Select(a => a.Description).ToList()
                    : [ex.RecommendedAction],
                AffectedEntityIds = [ex.EntityId.ToString()],
                AffectedEntities = [ex.EntityDisplayName],
                RelevantExceptionIds = [ex.Id],
                TargetModule = ex.RelatedModule,
                TargetRoute = primary?.Route ?? ex.RelatedRoute,
                IsAdvisory = true
            };

            if (dto.PriorityTier == "Urgent")
                urgent.Add(dto);
            else
                optimization.Add(dto);
        }

        if (snapshot is not null && urgent.Count == 0 && optimization.Count == 0)
        {
            var availableTruck = snapshot.Trucks.FirstOrDefault(t => t.Status == Models.TruckStatus.Available);
            if (availableTruck is not null)
            {
                optimization.Add(new ControlTowerContextRecommendationDto
                {
                    Id = $"REC:OPT:{availableTruck.Id}",
                    PriorityTier = "Optimization",
                    Title = $"Optimize load planning for {availableTruck.TruckCode}",
                    Rationale = $"Truck {availableTruck.TruckCode} is Available with {availableTruck.MaxWeightCapacity:0.##} kg capacity and zero active exceptions.",
                    ActionableSteps = ["Review eligible parcels in 3D Load Planner to maximize cargo utilization."],
                    AffectedEntityIds = [availableTruck.Id.ToString()],
                    AffectedEntities = [availableTruck.TruckCode],
                    RelevantExceptionIds = [],
                    TargetModule = "3D Load Planner",
                    TargetRoute = "/load-planner",
                    IsAdvisory = true
                });
            }
        }

        return new ControlTowerRecommendationsResponse
        {
            UrgentRecommendations = urgent,
            OptimizationSuggestions = optimization,
            Provider = "Deterministic",
            Model = "C#-Analyzer",
            IsLlmGenerated = false,
            GeneratedAtUtc = DateTime.UtcNow
        };
    }

    private static TimeSpan ComputeRetryDelay(HttpResponseMessage response, int attempt)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta && delta > TimeSpan.Zero)
            return delta <= TimeSpan.FromSeconds(10) ? delta : TimeSpan.FromSeconds(10);

        if (response.Headers.RetryAfter?.Date is { } date)
        {
            var diff = date - DateTimeOffset.UtcNow;
            if (diff > TimeSpan.Zero)
                return diff <= TimeSpan.FromSeconds(10) ? diff : TimeSpan.FromSeconds(10);
        }

        return ComputeBackoffWithJitter(attempt);
    }

    private static TimeSpan ComputeBackoffWithJitter(int attempt)
    {
        var baseMs = 300 * (1 << attempt);
        var jitterMs = Random.Shared.Next(50, 200);
        return TimeSpan.FromMilliseconds(baseMs + jitterMs);
    }

    private static string ComputeKey(string operation, string model, string prompt)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{operation}\n{model}\n{prompt}"));
        return Convert.ToHexString(bytes);
    }

    private static (string? Text, string? FailureReason) ExtractCandidateText(string geminiResponseJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(geminiResponseJson);
            if (!doc.RootElement.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0)
                return (null, "Response JSON contained no candidates.");

            var first = candidates[0];
            if (!first.TryGetProperty("content", out var content) ||
                !content.TryGetProperty("parts", out var parts) ||
                parts.GetArrayLength() == 0)
            {
                var finishReason = first.TryGetProperty("finishReason", out var fr) ? fr.GetString() : "unknown";
                return (null, $"First candidate contained no content parts (finishReason: {finishReason}).");
            }

            string? candidateText = null;
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("thought", out var thoughtProp) &&
                    thoughtProp.ValueKind == JsonValueKind.True)
                {
                    continue;
                }

                if (part.TryGetProperty("text", out var textProp))
                {
                    var val = textProp.GetString();
                    if (!string.IsNullOrWhiteSpace(val))
                        candidateText = val;
                }
            }

            if (string.IsNullOrWhiteSpace(candidateText))
                return (null, "Candidate parts contained no non-thought text payload.");

            return (StripMarkdownFences(candidateText), null);
        }
        catch (JsonException ex)
        {
            return (null, $"Invalid Gemini envelope JSON: {ex.Message}");
        }
    }

    private static string StripMarkdownFences(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
            return trimmed;

        var firstNewline = trimmed.IndexOf('\n');
        if (firstNewline >= 0)
            trimmed = trimmed[(firstNewline + 1)..];

        if (trimmed.EndsWith("```", StringComparison.Ordinal))
            trimmed = trimmed[..^3];

        return trimmed.Trim();
    }

    private static object OverviewSchema() => new
    {
        type = "OBJECT",
        required = new[] { "executiveSummary", "keyInsights", "commonBottlenecks", "recommendedActions", "referencedExceptions" },
        properties = new
        {
            executiveSummary = new { type = "STRING" },
            keyInsights = new { type = "ARRAY", items = new { type = "STRING" } },
            commonBottlenecks = new { type = "ARRAY", items = new { type = "STRING" } },
            recommendedActions = new { type = "ARRAY", items = new { type = "STRING" } },
            referencedExceptions = new
            {
                type = "ARRAY",
                items = new
                {
                    type = "OBJECT",
                    required = new[] { "exceptionId", "ruleCode", "entityId" },
                    properties = new
                    {
                        exceptionId = new { type = "STRING" },
                        ruleCode = new { type = "STRING" },
                        entityId = new { type = "STRING" }
                    }
                }
            }
        }
    };

    private static object ExplainSchema() => new
    {
        type = "OBJECT",
        required = new[] { "exceptionId", "ruleCode", "entityId", "urgency", "confirmedFacts", "potentialImpacts", "rootCauseAnalysis", "operationalImpact", "recommendedResolution" },
        properties = new
        {
            exceptionId = new { type = "STRING" },
            ruleCode = new { type = "STRING" },
            entityId = new { type = "STRING" },
            urgency = new { type = "STRING" },
            confirmedFacts = new { type = "ARRAY", items = new { type = "STRING" } },
            potentialImpacts = new { type = "ARRAY", items = new { type = "STRING" } },
            rootCauseAnalysis = new { type = "STRING" },
            operationalImpact = new { type = "STRING" },
            recommendedResolution = new { type = "ARRAY", items = new { type = "STRING" } }
        }
    };

    private static object AskSchema() => new
    {
        type = "OBJECT",
        required = new[] { "answer", "supportingFacts", "unavailableDataNotes", "referencedExceptionIds", "referencedEntityIds", "suggestedRoutes" },
        properties = new
        {
            answer = new { type = "STRING" },
            supportingFacts = new { type = "ARRAY", items = new { type = "STRING" } },
            unavailableDataNotes = new { type = "ARRAY", items = new { type = "STRING" } },
            referencedExceptionIds = new { type = "ARRAY", items = new { type = "STRING" } },
            referencedEntityIds = new { type = "ARRAY", items = new { type = "STRING" } },
            suggestedRoutes = new { type = "ARRAY", items = new { type = "STRING" } }
        }
    };

    private static object RecommendationsSchema() => new
    {
        type = "OBJECT",
        required = new[] { "urgentRecommendations", "optimizationSuggestions" },
        properties = new
        {
            urgentRecommendations = RecommendationArraySchema(),
            optimizationSuggestions = RecommendationArraySchema()
        }
    };

    private static object RecommendationArraySchema() => new
    {
        type = "ARRAY",
        items = new
        {
            type = "OBJECT",
            required = new[] { "id", "priorityTier", "title", "rationale", "actionableSteps", "affectedEntityIds", "affectedEntities", "relevantExceptionIds", "targetModule", "targetRoute" },
            properties = new
            {
                id = new { type = "STRING" },
                priorityTier = new { type = "STRING" },
                title = new { type = "STRING" },
                rationale = new { type = "STRING" },
                actionableSteps = new { type = "ARRAY", items = new { type = "STRING" } },
                affectedEntityIds = new { type = "ARRAY", items = new { type = "STRING" } },
                affectedEntities = new { type = "ARRAY", items = new { type = "STRING" } },
                relevantExceptionIds = new { type = "ARRAY", items = new { type = "STRING" } },
                targetModule = new { type = "STRING" },
                targetRoute = new { type = "STRING" }
            }
        }
    };
}
