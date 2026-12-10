using CubeTwin.Api.DTOs;
using CubeTwin.Api.Services;
using Xunit;

namespace CubeTwin.Api.Tests;

public class ControlTowerPhase2Tests
{
    private static readonly DateTime FixedNowUtc = new(2026, 12, 4, 15, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(ControlTowerAnalyzerService.RuleCodes.ParcelException, ControlTowerSeverity.Critical, "Parcel", "/parcels")]
    [InlineData(ControlTowerAnalyzerService.RuleCodes.MeasurementPending, ControlTowerSeverity.Warning, "Parcel", "/conveyor-vision/verify")]
    [InlineData(ControlTowerAnalyzerService.RuleCodes.UnassignedParcel, ControlTowerSeverity.Warning, "Parcel", "/load-planner")]
    [InlineData(ControlTowerAnalyzerService.RuleCodes.UnplacedParcels, ControlTowerSeverity.High, "LoadingPlan", "/load-planner")]
    [InlineData(ControlTowerAnalyzerService.RuleCodes.TruckCapacityRisk, ControlTowerSeverity.Critical, "Truck", "/trucks")]
    [InlineData(ControlTowerAnalyzerService.RuleCodes.TruckMaintenanceConflict, ControlTowerSeverity.High, "Truck", "/trucks")]
    [InlineData(ControlTowerAnalyzerService.RuleCodes.StaleLoadingPlan, ControlTowerSeverity.Warning, "LoadingPlan", "/load-planner")]
    public void EnrichException_AllSevenRules_PopulatesGroundedImpactAndAdvisoryActions(
        string ruleCode,
        ControlTowerSeverity severity,
        string entityType,
        string expectedRoutePrefix)
    {
        var service = new ControlTowerExplanationService();
        var dto = new ControlTowerExceptionDto
        {
            Id = $"{ruleCode}:{entityType}:test",
            RuleCode = ruleCode,
            Severity = severity,
            Category = "Test",
            EntityType = entityType,
            EntityId = Guid.NewGuid(),
            EntityDisplayName = "ENT-01",
            Summary = $"Summary for {ruleCode}",
            DetectedAtUtc = FixedNowUtc
        };

        service.EnrichException(dto);

        Assert.False(string.IsNullOrWhiteSpace(dto.RootCause));
        Assert.Contains("Confirmed fact:", dto.ImpactAssessment);
        Assert.Contains("Potential impact:", dto.ImpactAssessment);
        Assert.NotEmpty(dto.RecommendedActions);
        Assert.All(dto.RecommendedActions, a => Assert.True(a.IsAdvisory));
        Assert.Contains(dto.RecommendedActions, a => a.Route.StartsWith(expectedRoutePrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void EnrichException_MissingOptionalEntityInfo_HandlesNullsSafely()
    {
        var service = new ControlTowerExplanationService();
        var id = Guid.NewGuid();
        var dto = new ControlTowerExceptionDto
        {
            RuleCode = ControlTowerAnalyzerService.RuleCodes.UnplacedParcels,
            Severity = ControlTowerSeverity.High,
            EntityType = "LoadingPlan",
            EntityId = id,
            EntityDisplayName = "",
            Summary = "Unplaced parcels detected",
            RootCause = ""
        };

        service.EnrichException(dto, context: null);

        Assert.Contains(id.ToString()[..8], dto.RootCause);
        Assert.Contains("Unspecified", dto.RootCause);
        Assert.NotEmpty(dto.ImpactAssessment);
        Assert.NotEmpty(dto.RecommendedActions);
    }

    [Fact]
    public void EnrichException_MeasurementPendingAndStalePlan_NeverClaimUnavailableHistoricalEvents()
    {
        var service = new ControlTowerExplanationService();

        var pending = new ControlTowerExceptionDto
        {
            RuleCode = ControlTowerAnalyzerService.RuleCodes.MeasurementPending,
            Severity = ControlTowerSeverity.Warning,
            EntityType = "Parcel",
            EntityId = Guid.NewGuid(),
            EntityDisplayName = "CV-999"
        };
        service.EnrichException(pending, new ControlTowerExplanationContext(RelevantTimestampUtc: FixedNowUtc.AddHours(-1)));

        Assert.Contains("not necessarily", pending.RootCause);
        Assert.DoesNotContain("delivered late", pending.RootCause, StringComparison.OrdinalIgnoreCase);

        var stale = new ControlTowerExceptionDto
        {
            RuleCode = ControlTowerAnalyzerService.RuleCodes.StaleLoadingPlan,
            Severity = ControlTowerSeverity.Warning,
            EntityType = "LoadingPlan",
            EntityId = Guid.NewGuid(),
            EntityDisplayName = "LP-999"
        };
        service.EnrichException(stale, new ControlTowerExplanationContext(RelevantTimestampUtc: FixedNowUtc.AddHours(-3)));

        Assert.Contains("not a dedicated status-transition audit log", stale.RootCause);
    }

    [Fact]
    public void OperationalBrief_EmptyExceptions_ReturnsPositiveFactualSummary()
    {
        var briefService = new ControlTowerOperationalBriefService();
        var analysis = new ControlTowerAnalysisResult
        {
            Summary = new ControlTowerSummaryDto
            {
                AnalyzedAtUtc = FixedNowUtc
            },
            Exceptions = []
        };

        var brief = briefService.GenerateBrief(analysis);

        Assert.Equal("Healthy", brief.OverallHealthStatus);
        Assert.Contains("No operational exceptions detected", brief.HealthSummary);
        Assert.Empty(brief.CriticalIssues);
        Assert.Empty(brief.HighPriorityIssues);
        Assert.Empty(brief.ImportantWarnings);
        Assert.Empty(brief.MostAffectedAreas);
        Assert.NotEmpty(brief.RecommendedPriorities);
        Assert.Equal(FixedNowUtc, brief.GeneratedAtUtc);
    }

    [Fact]
    public void OperationalBrief_MultipleExceptions_GroupsSeveritiesAreasAndPriorities()
    {
        var explanationService = new ControlTowerExplanationService();
        var briefService = new ControlTowerOperationalBriefService();

        var e1 = new ControlTowerExceptionDto
        {
            RuleCode = ControlTowerAnalyzerService.RuleCodes.TruckCapacityRisk,
            Severity = ControlTowerSeverity.Critical,
            Category = "Fleet & Capacity",
            EntityType = "Truck",
            EntityId = Guid.NewGuid(),
            EntityDisplayName = "TRK-104",
            Summary = "Truck TRK-104 is over weight capacity."
        };
        var e2 = new ControlTowerExceptionDto
        {
            RuleCode = ControlTowerAnalyzerService.RuleCodes.UnplacedParcels,
            Severity = ControlTowerSeverity.High,
            Category = "Load Planning",
            EntityType = "LoadingPlan",
            EntityId = Guid.NewGuid(),
            EntityDisplayName = "LP-100",
            Summary = "Loading plan LP-100 has 2 unplaced parcels."
        };
        var e3 = new ControlTowerExceptionDto
        {
            RuleCode = ControlTowerAnalyzerService.RuleCodes.MeasurementPending,
            Severity = ControlTowerSeverity.Warning,
            Category = "Conveyor Vision",
            EntityType = "Parcel",
            EntityId = Guid.NewGuid(),
            EntityDisplayName = "CV-100",
            Summary = "Parcel CV-100 has remained PENDING."
        };

        explanationService.EnrichException(e1);
        explanationService.EnrichException(e2);
        explanationService.EnrichException(e3);

        var analysis = new ControlTowerAnalysisResult
        {
            Summary = new ControlTowerSummaryDto
            {
                TotalExceptions = 3,
                CriticalCount = 1,
                HighCount = 1,
                WarningCount = 1,
                AffectedParcelCount = 1,
                AffectedTruckCount = 1,
                AffectedLoadingPlanCount = 1,
                AnalyzedAtUtc = FixedNowUtc
            },
            Exceptions = [e1, e2, e3]
        };

        var brief = briefService.GenerateBrief(analysis);

        Assert.Equal("Critical", brief.OverallHealthStatus);
        Assert.Contains("3 operational exceptions", brief.HealthSummary);
        Assert.Single(brief.CriticalIssues);
        Assert.Single(brief.HighPriorityIssues);
        Assert.Single(brief.ImportantWarnings);
        Assert.Equal(3, brief.MostAffectedAreas.Count);
        Assert.Equal(3, brief.RecommendedPriorities.Count);
        Assert.StartsWith("[Critical]", brief.RecommendedPriorities[0]);
    }
}
