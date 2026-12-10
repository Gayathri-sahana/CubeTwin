using CubeTwin.Api.DTOs;

namespace CubeTwin.Api.Services;

public interface IControlTowerOperationalBriefService
{
    ControlTowerOperationalBriefDto GenerateBrief(ControlTowerAnalysisResult analysis);
}

/// <summary>
/// Synthesizes a concise, factual operational brief from a ControlTowerAnalysisResult.
/// </summary>
public class ControlTowerOperationalBriefService : IControlTowerOperationalBriefService
{
    public ControlTowerOperationalBriefDto GenerateBrief(ControlTowerAnalysisResult analysis)
    {
        var exceptions = analysis.Exceptions ?? [];
        var summary = analysis.Summary ?? new ControlTowerSummaryDto();
        var generatedAt = summary.AnalyzedAtUtc == default ? DateTime.UtcNow : summary.AnalyzedAtUtc;

        if (exceptions.Count == 0)
        {
            return new ControlTowerOperationalBriefDto
            {
                OverallHealthStatus = "Healthy",
                HealthSummary = "No operational exceptions detected across parcels, trucks, or loading plans at this time.",
                CriticalIssues = [],
                HighPriorityIssues = [],
                ImportantWarnings = [],
                MostAffectedAreas = [],
                RecommendedPriorities = ["Continue routine monitoring in Parcel Management, Conveyor Vision, and 3D Load Planner."],
                GeneratedAtUtc = generatedAt
            };
        }

        var criticalIssues = exceptions
            .Where(e => e.Severity == ControlTowerSeverity.Critical)
            .Select(e => $"{e.EntityDisplayName}: {e.Summary}")
            .ToList();

        var highPriorityIssues = exceptions
            .Where(e => e.Severity == ControlTowerSeverity.High)
            .Select(e => $"{e.EntityDisplayName}: {e.Summary}")
            .ToList();

        var importantWarnings = exceptions
            .Where(e => e.Severity == ControlTowerSeverity.Warning)
            .Select(e => $"{e.EntityDisplayName}: {e.Summary}")
            .ToList();

        var mostAffectedAreas = exceptions
            .GroupBy(e => string.IsNullOrWhiteSpace(e.Category) ? "General" : e.Category)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{g.Key} ({g.Count()} {(g.Count() == 1 ? "exception" : "exceptions")})")
            .ToList();

        var priorities = exceptions
            .OrderBy(e => e.Severity)
            .Select(e =>
            {
                var primaryAction = e.RecommendedActions.FirstOrDefault()?.Description ?? e.RecommendedAction;
                return $"[{e.Severity}] {e.EntityDisplayName}: {primaryAction}";
            })
            .Distinct()
            .Take(5)
            .ToList();

        var healthStatus = criticalIssues.Count > 0
            ? "Critical"
            : "AttentionRequired";

        var healthSummary =
            $"Detected {exceptions.Count} operational {(exceptions.Count == 1 ? "exception" : "exceptions")} " +
            $"({criticalIssues.Count} Critical, {highPriorityIssues.Count} High, {importantWarnings.Count} Warning) " +
            $"affecting {summary.AffectedParcelCount} parcel(s), {summary.AffectedTruckCount} truck(s), and {summary.AffectedLoadingPlanCount} loading plan(s).";

        return new ControlTowerOperationalBriefDto
        {
            OverallHealthStatus = healthStatus,
            HealthSummary = healthSummary,
            CriticalIssues = criticalIssues,
            HighPriorityIssues = highPriorityIssues,
            ImportantWarnings = importantWarnings,
            MostAffectedAreas = mostAffectedAreas,
            RecommendedPriorities = priorities,
            GeneratedAtUtc = generatedAt
        };
    }
}
