using CubeTwin.Api.DTOs;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/control-tower")]
[Authorize(Policy = AuthPolicies.ControlTowerAccess)]
public class ControlTowerController : ControllerBase
{
    private readonly IControlTowerAnalyzerService _analyzer;
    private readonly IControlTowerOperationalBriefService _briefService;
    private readonly ILlmControlTowerProvider? _llmProvider;

    public ControlTowerController(
        IControlTowerAnalyzerService analyzer,
        IControlTowerOperationalBriefService briefService,
        ILlmControlTowerProvider? llmProvider = null)
    {
        _analyzer = analyzer;
        _briefService = briefService;
        _llmProvider = llmProvider;
    }

    // GET /api/control-tower/overview
    [HttpGet("overview")]
    public async Task<ActionResult<ControlTowerOverviewResponse>> GetOverview(CancellationToken ct)
    {
        var analysis = await _analyzer.AnalyzeAsync(ct: ct);
        var brief = _briefService.GenerateBrief(analysis);
        var llmInsight = _llmProvider is not null && analysis.Exceptions.Count > 0
            ? await _llmProvider.GenerateInsightAsync(analysis, brief, ct)
            : null;

        return Ok(new ControlTowerOverviewResponse
        {
            OverallHealthStatus = brief.OverallHealthStatus,
            TotalExceptions = analysis.Summary.TotalExceptions,
            CriticalCount = analysis.Summary.CriticalCount,
            HighCount = analysis.Summary.HighCount,
            WarningCount = analysis.Summary.WarningCount,
            InfoCount = analysis.Summary.InfoCount,
            AffectedParcelCount = analysis.Summary.AffectedParcelCount,
            AffectedTruckCount = analysis.Summary.AffectedTruckCount,
            AffectedLoadingPlanCount = analysis.Summary.AffectedLoadingPlanCount,
            OperationalBrief = brief,
            LlmInsight = llmInsight,
            MostAffectedAreas = brief.MostAffectedAreas,
            RecommendedPriorities = brief.RecommendedPriorities,
            AnalyzedAtUtc = analysis.Summary.AnalyzedAtUtc
        });
    }

    // GET /api/control-tower/exceptions?severity=Critical&category=Load%20Planning&entityType=Truck
    [HttpGet("exceptions")]
    public async Task<ActionResult<List<ControlTowerExceptionDto>>> GetExceptions(
        [FromQuery] ControlTowerSeverity? severity = null,
        [FromQuery] string? category = null,
        [FromQuery] string? entityType = null,
        CancellationToken ct = default)
    {
        var analysis = await _analyzer.AnalyzeAsync(ct: ct);
        IEnumerable<ControlTowerExceptionDto> query = analysis.Exceptions;

        if (severity.HasValue)
            query = query.Where(e => e.Severity == severity.Value);

        if (!string.IsNullOrWhiteSpace(category))
        {
            var cat = category.Trim();
            query = query.Where(e => string.Equals(e.Category, cat, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(entityType))
        {
            var et = entityType.Trim();
            query = query.Where(e => string.Equals(e.EntityType, et, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = query
            .OrderBy(e => e.Severity)
            .ThenByDescending(e => e.DetectedAtUtc)
            .ThenBy(e => e.EntityDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Ok(filtered);
    }

    // GET /api/control-tower/exceptions/{id}
    [HttpGet("exceptions/{id}")]
    public async Task<ActionResult<ControlTowerExceptionDto>> GetExceptionById(
        string id,
        CancellationToken ct = default)
    {
        var decodedId = Uri.UnescapeDataString(id);
        var analysis = await _analyzer.AnalyzeAsync(ct: ct);

        var match = analysis.Exceptions.FirstOrDefault(e =>
            string.Equals(e.Id, decodedId, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Control Tower exception not found",
                Detail = $"No active exception exists with id '{decodedId}'."
            });
        }

        return Ok(match);
    }

    // POST /api/control-tower/exceptions/{id}/explain
    [HttpPost("exceptions/{id}/explain")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<ControlTowerExplainExceptionResponse>> ExplainException(
        string id,
        CancellationToken ct = default)
    {
        var decodedId = Uri.UnescapeDataString(id);
        var analysis = await _analyzer.AnalyzeAsync(ct: ct);
        var match = analysis.Exceptions.FirstOrDefault(e =>
            string.Equals(e.Id, decodedId, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Control Tower exception not found",
                Detail = $"No active exception exists with id '{decodedId}'."
            });
        }

        var snapshot = await _analyzer.GetOperationalSnapshotAsync(ct);
        if (_llmProvider is not null)
        {
            var explanation = await _llmProvider.ExplainExceptionAsync(match, analysis, snapshot, ct);
            return Ok(explanation);
        }

        return Ok(new ControlTowerExplainExceptionResponse
        {
            ExceptionId = match.Id,
            RuleCode = match.RuleCode,
            EntityId = match.EntityId.ToString(),
            EntityDisplayName = match.EntityDisplayName,
            Urgency = match.Severity.ToString(),
            ConfirmedFacts = [match.Summary, match.RootCause],
            PotentialImpacts = [match.ImpactAssessment],
            RootCauseAnalysis = match.RootCause,
            OperationalImpact = match.ImpactAssessment,
            RecommendedResolution = match.RecommendedActions.Select(a => $"{a.Title}: {a.Description}").ToList(),
            Provider = "Deterministic",
            Model = "C#-Analyzer",
            IsLlmGenerated = false,
            GeneratedAtUtc = DateTime.UtcNow
        });
    }

    // POST /api/control-tower/ask
    [HttpPost("ask")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<ControlTowerAskResponse>> Ask(
        ControlTowerAskRequest request,
        CancellationToken ct = default)
    {
        var analysis = await _analyzer.AnalyzeAsync(ct: ct);
        var brief = _briefService.GenerateBrief(analysis);
        var snapshot = await _analyzer.GetOperationalSnapshotAsync(ct);

        if (_llmProvider is not null)
        {
            var answer = await _llmProvider.AskAsync(request.Question.Trim(), request.History, analysis, brief, snapshot, ct);
            return Ok(answer);
        }

        return Ok(new ControlTowerAskResponse
        {
            Answer = brief.HealthSummary,
            SupportingFacts = [brief.HealthSummary],
            UnavailableDataNotes = ["LLM provider is not configured."],
            Provider = "Deterministic",
            Model = "C#-Analyzer",
            IsLlmGenerated = false,
            GeneratedAtUtc = DateTime.UtcNow
        });
    }

    // GET /api/control-tower/recommendations
    [HttpGet("recommendations")]
    public async Task<ActionResult<ControlTowerRecommendationsResponse>> GetRecommendations(
        CancellationToken ct = default)
    {
        var analysis = await _analyzer.AnalyzeAsync(ct: ct);
        var brief = _briefService.GenerateBrief(analysis);
        var snapshot = await _analyzer.GetOperationalSnapshotAsync(ct);

        if (_llmProvider is not null)
        {
            var recs = await _llmProvider.GenerateRecommendationsAsync(analysis, brief, snapshot, ct);
            return Ok(recs);
        }

        return Ok(new ControlTowerRecommendationsResponse
        {
            Provider = "Deterministic",
            Model = "C#-Analyzer",
            IsLlmGenerated = false,
            GeneratedAtUtc = DateTime.UtcNow
        });
    }
}
