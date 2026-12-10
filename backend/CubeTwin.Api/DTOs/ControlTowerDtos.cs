namespace CubeTwin.Api.DTOs;

public enum ControlTowerSeverity
{
    Critical,
    High,
    Warning,
    Info
}

public class ControlTowerActionDto
{
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Route { get; set; } = string.Empty;
    public bool IsAdvisory { get; set; } = true;
}

public class ControlTowerExceptionDto
{
    public string Id { get; set; } = string.Empty;
    public string RuleCode { get; set; } = string.Empty;
    public ControlTowerSeverity Severity { get; set; }
    public string Category { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public string EntityDisplayName { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string RootCause { get; set; } = string.Empty;
    public string ImpactAssessment { get; set; } = string.Empty;
    public string RecommendedAction { get; set; } = string.Empty;
    public List<ControlTowerActionDto> RecommendedActions { get; set; } = new();
    public DateTime DetectedAtUtc { get; set; }
    public string RelatedModule { get; set; } = string.Empty;
    public string RelatedRoute { get; set; } = string.Empty;
}

public class ControlTowerOperationalBriefDto
{
    public string OverallHealthStatus { get; set; } = "Healthy";
    public string HealthSummary { get; set; } = string.Empty;
    public List<string> CriticalIssues { get; set; } = new();
    public List<string> HighPriorityIssues { get; set; } = new();
    public List<string> ImportantWarnings { get; set; } = new();
    public List<string> MostAffectedAreas { get; set; } = new();
    public List<string> RecommendedPriorities { get; set; } = new();
    public DateTime GeneratedAtUtc { get; set; }
}

public class ControlTowerSummaryDto
{
    public int TotalExceptions { get; set; }
    public int CriticalCount { get; set; }
    public int HighCount { get; set; }
    public int WarningCount { get; set; }
    public int InfoCount { get; set; }
    public int AffectedParcelCount { get; set; }
    public int AffectedTruckCount { get; set; }
    public int AffectedLoadingPlanCount { get; set; }
    public DateTime AnalyzedAtUtc { get; set; }
}

public class ControlTowerAnalysisResult
{
    public ControlTowerSummaryDto Summary { get; set; } = new();
    public List<ControlTowerExceptionDto> Exceptions { get; set; } = new();
}

public class ControlTowerLlmReferencedExceptionDto
{
    public string ExceptionId { get; set; } = string.Empty;
    public string RuleCode { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
}

public class ControlTowerLlmInsightDto
{
    public string ExecutiveSummary { get; set; } = string.Empty;
    public List<string> KeyInsights { get; set; } = new();
    public List<string> CommonBottlenecks { get; set; } = new();
    public List<string> RecommendedActions { get; set; } = new();
    public List<ControlTowerLlmReferencedExceptionDto> ReferencedExceptions { get; set; } = new();
    public string Provider { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public bool IsLlmGenerated { get; set; }
    public DateTime GeneratedAtUtc { get; set; }
}

public class ControlTowerOverviewResponse
{
    public string OverallHealthStatus { get; set; } = "Healthy";
    public int TotalExceptions { get; set; }
    public int CriticalCount { get; set; }
    public int HighCount { get; set; }
    public int WarningCount { get; set; }
    public int InfoCount { get; set; }
    public int AffectedParcelCount { get; set; }
    public int AffectedTruckCount { get; set; }
    public int AffectedLoadingPlanCount { get; set; }
    public ControlTowerOperationalBriefDto OperationalBrief { get; set; } = new();
    public ControlTowerLlmInsightDto? LlmInsight { get; set; }
    public List<string> MostAffectedAreas { get; set; } = new();
    public List<string> RecommendedPriorities { get; set; } = new();
    public DateTime AnalyzedAtUtc { get; set; }
}

public class ControlTowerExplainExceptionResponse
{
    public string ExceptionId { get; set; } = string.Empty;
    public string RuleCode { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string EntityDisplayName { get; set; } = string.Empty;
    public string Urgency { get; set; } = string.Empty;
    public List<string> ConfirmedFacts { get; set; } = new();
    public List<string> PotentialImpacts { get; set; } = new();
    public string RootCauseAnalysis { get; set; } = string.Empty;
    public string OperationalImpact { get; set; } = string.Empty;
    public List<string> RecommendedResolution { get; set; } = new();
    public string Provider { get; set; } = "Deterministic";
    public string Model { get; set; } = string.Empty;
    public bool IsLlmGenerated { get; set; }
    public DateTime GeneratedAtUtc { get; set; }
}

public class ControlTowerConversationMessageDto
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = string.Empty;
}

public class ControlTowerAskRequest
{
    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.StringLength(1000, MinimumLength = 2)]
    public string Question { get; set; } = string.Empty;

    public List<ControlTowerConversationMessageDto>? History { get; set; }
}

public class ControlTowerAskResponse
{
    public string Answer { get; set; } = string.Empty;
    public List<string> SupportingFacts { get; set; } = new();
    public List<string> UnavailableDataNotes { get; set; } = new();
    public List<string> ReferencedExceptionIds { get; set; } = new();
    public List<string> ReferencedEntityIds { get; set; } = new();
    public List<string> SuggestedRoutes { get; set; } = new();
    public string Provider { get; set; } = "Deterministic";
    public string Model { get; set; } = string.Empty;
    public bool IsLlmGenerated { get; set; }
    public DateTime GeneratedAtUtc { get; set; }
}

public class ControlTowerContextRecommendationDto
{
    public string Id { get; set; } = string.Empty;
    public string PriorityTier { get; set; } = "Urgent"; // "Urgent" or "Optimization"
    public string Title { get; set; } = string.Empty;
    public string Rationale { get; set; } = string.Empty;
    public List<string> ActionableSteps { get; set; } = new();
    public List<string> AffectedEntityIds { get; set; } = new();
    public List<string> AffectedEntities { get; set; } = new();
    public List<string> RelevantExceptionIds { get; set; } = new();
    public string TargetModule { get; set; } = string.Empty;
    public string TargetRoute { get; set; } = string.Empty;
    public bool IsAdvisory { get; set; } = true;
}

public class ControlTowerRecommendationsResponse
{
    public List<ControlTowerContextRecommendationDto> UrgentRecommendations { get; set; } = new();
    public List<ControlTowerContextRecommendationDto> OptimizationSuggestions { get; set; } = new();
    public string Provider { get; set; } = "Deterministic";
    public string Model { get; set; } = string.Empty;
    public bool IsLlmGenerated { get; set; }
    public DateTime GeneratedAtUtc { get; set; }
}
