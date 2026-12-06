using System.Text.Json;
using System.Text.RegularExpressions;
using CubeTwin.Api.DTOs;

namespace CubeTwin.Api.Services;

public record LlmValidationResult(
    bool IsValid,
    ControlTowerLlmInsightDto? Insight,
    string? RejectionReason);

public record LlmTypedValidationResult<T>(
    bool IsValid,
    T? Value,
    string? RejectionReason);

/// <summary>
/// Strictly validates all Gemini JSON outputs against supplied ControlTower facts
/// so hallucinated exception IDs, entity IDs, mismatched RuleCodes, unsupported numbers,
/// invalid routes, or claims of executed mutations are rejected.
/// </summary>
public partial class ControlTowerLlmValidator
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] ExecutedActionPhrases =
    [
        "was reassigned",
        "has been reassigned",
        "have been reassigned",
        "already confirmed",
        "has been confirmed",
        "automatically moved",
        "automatically deleted",
        "updated truck status",
        "deleted the plan",
        "executed the action"
    ];

    private static readonly string[] AllowedRoutePrefixes =
    [
        "/parcels",
        "/trucks",
        "/load-planner",
        "/conveyor-vision",
        "/control-tower",
        "/"
    ];

    [GeneratedRegex(@"\b\d+(?:\.\d+)?\b")]
    private static partial Regex NumberTokenRegex();

    public LlmValidationResult Validate(
        string rawJson,
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalBriefDto brief,
        string provider,
        string model)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return new LlmValidationResult(false, null, "Empty LLM response.");

        ControlTowerLlmInsightDto? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<ControlTowerLlmInsightDto>(rawJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            return new LlmValidationResult(false, null, $"Malformed JSON: {ex.Message}");
        }

        if (parsed is null || string.IsNullOrWhiteSpace(parsed.ExecutiveSummary))
            return new LlmValidationResult(false, null, "Missing required ExecutiveSummary.");

        if (parsed.KeyInsights is null || parsed.CommonBottlenecks is null ||
            parsed.RecommendedActions is null || parsed.ReferencedExceptions is null)
        {
            return new LlmValidationResult(false, null, "Missing required array fields.");
        }

        var byId = analysis.Exceptions.ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var refEx in parsed.ReferencedExceptions)
        {
            if (string.IsNullOrWhiteSpace(refEx.ExceptionId)
                || !byId.TryGetValue(refEx.ExceptionId.Trim(), out var actual))
            {
                return new LlmValidationResult(false, null, $"Referenced unknown ExceptionId '{refEx.ExceptionId}'.");
            }

            if (!string.Equals(refEx.RuleCode?.Trim(), actual.RuleCode, StringComparison.OrdinalIgnoreCase))
            {
                return new LlmValidationResult(false, null, $"Mismatched RuleCode '{refEx.RuleCode}' for '{refEx.ExceptionId}'.");
            }

            if (!string.Equals(refEx.EntityId?.Trim(), actual.EntityId.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return new LlmValidationResult(false, null, $"Mismatched EntityId '{refEx.EntityId}' for '{refEx.ExceptionId}'.");
            }
        }

        var execCheck = CheckNoExecutedActionClaims(parsed.RecommendedActions);
        if (execCheck is not null)
            return new LlmValidationResult(false, null, execCheck);

        var allowedNumbers = ExtractAllowedNumbers(analysis, brief);
        var textSegments = new List<string> { parsed.ExecutiveSummary };
        textSegments.AddRange(parsed.KeyInsights);
        textSegments.AddRange(parsed.CommonBottlenecks);
        textSegments.AddRange(parsed.RecommendedActions);

        var numCheck = CheckAllowedNumbers(textSegments, allowedNumbers);
        if (numCheck is not null)
            return new LlmValidationResult(false, null, numCheck);

        parsed.Provider = provider;
        parsed.Model = model;
        parsed.IsLlmGenerated = true;
        parsed.GeneratedAtUtc = DateTime.UtcNow;

        return new LlmValidationResult(true, parsed, null);
    }

    public LlmTypedValidationResult<ControlTowerExplainExceptionResponse> ValidateExceptionExplanation(
        string rawJson,
        ControlTowerExceptionDto targetException,
        string contextJson,
        string provider,
        string model)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return new(false, null, "Empty LLM response.");

        ControlTowerExplainExceptionResponse? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<ControlTowerExplainExceptionResponse>(rawJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            return new(false, null, $"Malformed JSON: {ex.Message}");
        }

        if (parsed is null ||
            string.IsNullOrWhiteSpace(parsed.RootCauseAnalysis) ||
            string.IsNullOrWhiteSpace(parsed.OperationalImpact) ||
            string.IsNullOrWhiteSpace(parsed.Urgency))
        {
            return new(false, null, "Missing required explanation fields.");
        }

        if (!string.Equals(parsed.ExceptionId?.Trim(), targetException.Id, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(parsed.RuleCode?.Trim(), targetException.RuleCode, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(parsed.EntityId?.Trim(), targetException.EntityId.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return new(false, null, "Explanation ExceptionId, RuleCode, or EntityId does not match target exception.");
        }

        var execCheck = CheckNoExecutedActionClaims(parsed.RecommendedResolution ?? []);
        if (execCheck is not null)
            return new(false, null, execCheck);

        var allowedNumbers = ExtractNumbersFromJson(contextJson);
        var segments = new List<string>
        {
            parsed.RootCauseAnalysis,
            parsed.OperationalImpact
        };
        segments.AddRange(parsed.ConfirmedFacts ?? []);
        segments.AddRange(parsed.PotentialImpacts ?? []);
        segments.AddRange(parsed.RecommendedResolution ?? []);

        var numCheck = CheckAllowedNumbers(segments, allowedNumbers);
        if (numCheck is not null)
            return new(false, null, numCheck);

        parsed.EntityDisplayName = targetException.EntityDisplayName;
        parsed.ConfirmedFacts ??= [];
        parsed.PotentialImpacts ??= [];
        parsed.RecommendedResolution ??= [];
        parsed.Provider = provider;
        parsed.Model = model;
        parsed.IsLlmGenerated = true;
        parsed.GeneratedAtUtc = DateTime.UtcNow;

        return new(true, parsed, null);
    }

    public LlmTypedValidationResult<ControlTowerAskResponse> ValidateAskResponse(
        string rawJson,
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalSnapshot? snapshot,
        string contextJson,
        string provider,
        string model)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return new(false, null, "Empty LLM response.");

        ControlTowerAskResponse? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<ControlTowerAskResponse>(rawJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            return new(false, null, $"Malformed JSON: {ex.Message}");
        }

        if (parsed is null || string.IsNullOrWhiteSpace(parsed.Answer))
            return new(false, null, "Missing required Answer.");

        var knownExceptionIds = analysis.Exceptions.Select(e => e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var exId in parsed.ReferencedExceptionIds ?? [])
        {
            if (!knownExceptionIds.Contains(exId.Trim()))
                return new(false, null, $"Referenced unknown ExceptionId '{exId}'.");
        }

        var knownEntityIds = CollectKnownEntityIds(analysis, snapshot);
        foreach (var entId in parsed.ReferencedEntityIds ?? [])
        {
            if (!knownEntityIds.Contains(entId.Trim()))
                return new(false, null, $"Referenced unknown EntityId '{entId}'.");
        }

        var execCheck = CheckNoExecutedActionClaims([parsed.Answer, .. (parsed.SupportingFacts ?? [])]);
        if (execCheck is not null)
            return new(false, null, execCheck);

        var allowedNumbers = ExtractNumbersFromJson(contextJson);
        var segments = new List<string> { parsed.Answer };
        segments.AddRange(parsed.SupportingFacts ?? []);
        segments.AddRange(parsed.UnavailableDataNotes ?? []);

        var numCheck = CheckAllowedNumbers(segments, allowedNumbers);
        if (numCheck is not null)
            return new(false, null, numCheck);

        parsed.SupportingFacts ??= [];
        parsed.UnavailableDataNotes ??= [];
        parsed.ReferencedExceptionIds ??= [];
        parsed.ReferencedEntityIds ??= [];
        parsed.SuggestedRoutes = (parsed.SuggestedRoutes ?? [])
            .Where(IsValidAppRoute)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        parsed.Provider = provider;
        parsed.Model = model;
        parsed.IsLlmGenerated = true;
        parsed.GeneratedAtUtc = DateTime.UtcNow;

        return new(true, parsed, null);
    }

    public LlmTypedValidationResult<ControlTowerRecommendationsResponse> ValidateRecommendations(
        string rawJson,
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalSnapshot? snapshot,
        string contextJson,
        string provider,
        string model)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return new(false, null, "Empty LLM response.");

        ControlTowerRecommendationsResponse? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<ControlTowerRecommendationsResponse>(rawJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            return new(false, null, $"Malformed JSON: {ex.Message}");
        }

        if (parsed is null || parsed.UrgentRecommendations is null || parsed.OptimizationSuggestions is null)
            return new(false, null, "Missing recommendation arrays.");

        var knownExceptionIds = analysis.Exceptions.Select(e => e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var knownEntityIds = CollectKnownEntityIds(analysis, snapshot);
        var allowedNumbers = ExtractNumbersFromJson(contextJson);
        var allItems = parsed.UrgentRecommendations.Concat(parsed.OptimizationSuggestions).ToList();
        var segments = new List<string>();

        foreach (var item in allItems)
        {
            if (string.IsNullOrWhiteSpace(item.Title) || string.IsNullOrWhiteSpace(item.Rationale))
                return new(false, null, "Recommendation missing Title or Rationale.");

            if (!IsValidAppRoute(item.TargetRoute))
                return new(false, null, $"Invalid TargetRoute '{item.TargetRoute}'.");

            foreach (var exId in item.RelevantExceptionIds ?? [])
            {
                if (!knownExceptionIds.Contains(exId.Trim()))
                    return new(false, null, $"Recommendation referenced unknown ExceptionId '{exId}'.");
            }

            foreach (var entId in item.AffectedEntityIds ?? [])
            {
                if (!knownEntityIds.Contains(entId.Trim()))
                    return new(false, null, $"Recommendation referenced unknown EntityId '{entId}'.");
            }

            var execCheck = CheckNoExecutedActionClaims([item.Title, item.Rationale, .. (item.ActionableSteps ?? [])]);
            if (execCheck is not null)
                return new(false, null, execCheck);

            item.IsAdvisory = true;
            segments.Add(item.Title);
            segments.Add(item.Rationale);
            segments.AddRange(item.ActionableSteps ?? []);
        }

        var numCheck = CheckAllowedNumbers(segments, allowedNumbers);
        if (numCheck is not null)
            return new(false, null, numCheck);

        parsed.Provider = provider;
        parsed.Model = model;
        parsed.IsLlmGenerated = true;
        parsed.GeneratedAtUtc = DateTime.UtcNow;

        return new(true, parsed, null);
    }

    private static string? CheckNoExecutedActionClaims(IEnumerable<string> texts)
    {
        foreach (var text in texts)
        {
            foreach (var forbidden in ExecutedActionPhrases)
            {
                if (text.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
                    return $"Output claims executed action: '{forbidden}'.";
            }
        }
        return null;
    }

    private static string? CheckAllowedNumbers(IEnumerable<string> segments, HashSet<string> allowedNumbers)
    {
        foreach (var segment in segments)
        {
            foreach (Match match in NumberTokenRegex().Matches(segment))
            {
                if (!allowedNumbers.Contains(match.Value))
                    return $"Unsupported numeric claim '{match.Value}' not present in operational context.";
            }
        }
        return null;
    }

    private static bool IsValidAppRoute(string? route)
    {
        if (string.IsNullOrWhiteSpace(route)) return false;
        return AllowedRoutePrefixes.Any(p => route.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    private static HashSet<string> CollectKnownEntityIds(
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalSnapshot? snapshot)
    {
        var ids = analysis.Exceptions
            .Select(e => e.EntityId.ToString())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (snapshot is not null)
        {
            foreach (var p in snapshot.Parcels) ids.Add(p.Id.ToString());
            foreach (var t in snapshot.Trucks) ids.Add(t.Id.ToString());
            foreach (var lp in snapshot.LoadingPlans) ids.Add(lp.Id.ToString());
            foreach (var r in snapshot.Routes ?? [])
            {
                ids.Add(r.Id.ToString());
                foreach (var s in r.Stops) ids.Add(s.Id.ToString());
            }
            foreach (var a in snapshot.ActiveAlerts ?? []) ids.Add(a.Id.ToString());
        }

        return ids;
    }

    private static HashSet<string> ExtractNumbersFromJson(string json)
    {
        var numbers = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in NumberTokenRegex().Matches(json))
            numbers.Add(m.Value);
        return numbers;
    }

    private static HashSet<string> ExtractAllowedNumbers(
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalBriefDto brief)
    {
        var numbers = new HashSet<string>(StringComparer.Ordinal)
        {
            analysis.Summary.TotalExceptions.ToString(),
            analysis.Summary.CriticalCount.ToString(),
            analysis.Summary.HighCount.ToString(),
            analysis.Summary.WarningCount.ToString(),
            analysis.Summary.InfoCount.ToString(),
            analysis.Summary.AffectedParcelCount.ToString(),
            analysis.Summary.AffectedTruckCount.ToString(),
            analysis.Summary.AffectedLoadingPlanCount.ToString()
        };

        void CollectFrom(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            foreach (Match m in NumberTokenRegex().Matches(text))
                numbers.Add(m.Value);
        }

        CollectFrom(brief.HealthSummary);
        foreach (var s in brief.MostAffectedAreas) CollectFrom(s);

        foreach (var ex in analysis.Exceptions)
        {
            CollectFrom(ex.EntityDisplayName);
            CollectFrom(ex.EntityId.ToString());
            CollectFrom(ex.Summary);
            CollectFrom(ex.RootCause);
            CollectFrom(ex.ImpactAssessment);
            CollectFrom(ex.RecommendedAction);
            foreach (var act in ex.RecommendedActions)
            {
                CollectFrom(act.Title);
                CollectFrom(act.Description);
            }
        }

        return numbers;
    }
}
