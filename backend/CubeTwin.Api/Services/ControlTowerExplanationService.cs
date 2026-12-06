using CubeTwin.Api.DTOs;

namespace CubeTwin.Api.Services;

public record ControlTowerExplanationContext(
    decimal? WeightKg = null,
    decimal? MaxWeightCapacityKg = null,
    decimal? WeightUtilizationPct = null,
    decimal? VolumeUtilizationPct = null,
    int? UnplacedCount = null,
    IReadOnlyList<string>? UnplacedReasons = null,
    DateTime? RelevantTimestampUtc = null);

public interface IControlTowerExplanationService
{
    void EnrichException(ControlTowerExceptionDto exception, ControlTowerExplanationContext? context = null);
}

/// <summary>
/// Deterministic root-cause, impact-assessment, and advisory-action generator.
/// Uses only confirmed database and detection facts without inventing historical events.
/// </summary>
public class ControlTowerExplanationService : IControlTowerExplanationService
{
    public void EnrichException(
        ControlTowerExceptionDto exception,
        ControlTowerExplanationContext? context = null)
    {
        var entityLabel = string.IsNullOrWhiteSpace(exception.EntityDisplayName)
            ? exception.EntityId.ToString()[..8]
            : exception.EntityDisplayName;

        switch (exception.RuleCode)
        {
            case ControlTowerAnalyzerService.RuleCodes.ParcelException:
                EnrichParcelException(exception, entityLabel, context);
                break;

            case ControlTowerAnalyzerService.RuleCodes.MeasurementPending:
                EnrichMeasurementPending(exception, entityLabel, context);
                break;

            case ControlTowerAnalyzerService.RuleCodes.UnassignedParcel:
                EnrichUnassignedParcel(exception, entityLabel, context);
                break;

            case ControlTowerAnalyzerService.RuleCodes.UnplacedParcels:
                EnrichUnplacedParcels(exception, entityLabel, context);
                break;

            case ControlTowerAnalyzerService.RuleCodes.TruckCapacityRisk:
                EnrichTruckCapacityRisk(exception, entityLabel, context);
                break;

            case ControlTowerAnalyzerService.RuleCodes.TruckMaintenanceConflict:
                EnrichTruckMaintenanceConflict(exception, entityLabel);
                break;

            case ControlTowerAnalyzerService.RuleCodes.StaleLoadingPlan:
                EnrichStaleLoadingPlan(exception, entityLabel, context);
                break;

            case ControlTowerAnalyzerService.RuleCodes.ActiveRouteWithUnplacedParcels:
                EnrichActiveRouteWithUnplacedParcels(exception, entityLabel);
                break;

            case ControlTowerAnalyzerService.RuleCodes.RouteLoadingPlanMismatch:
                EnrichRouteLoadingPlanMismatch(exception, entityLabel);
                break;

            case ControlTowerAnalyzerService.RuleCodes.RouteStopSequenceBlock:
                EnrichRouteStopSequenceBlock(exception, entityLabel);
                break;

            case ControlTowerAnalyzerService.RuleCodes.RouteExecutionRisk:
                EnrichRouteExecutionRisk(exception, entityLabel);
                break;

            case ControlTowerAnalyzerService.RuleCodes.ActiveOperationalAlert:
                EnrichActiveOperationalAlert(exception, entityLabel);
                break;

            default:
                if (string.IsNullOrWhiteSpace(exception.ImpactAssessment))
                {
                    exception.ImpactAssessment =
                        $"Confirmed fact: {exception.Summary} Potential impact: operational processing for {exception.EntityType} {entityLabel} may require manual review.";
                }
                if (exception.RecommendedActions.Count == 0 && !string.IsNullOrWhiteSpace(exception.RecommendedAction))
                {
                    exception.RecommendedActions.Add(new ControlTowerActionDto
                    {
                        Title = "Review affected record",
                        Description = exception.RecommendedAction,
                        Route = string.IsNullOrWhiteSpace(exception.RelatedRoute) ? "/" : exception.RelatedRoute,
                        IsAdvisory = true
                    });
                }
                break;
        }
    }

    private static void EnrichParcelException(
        ControlTowerExceptionDto ex,
        string label,
        ControlTowerExplanationContext? ctx)
    {
        var updatedNote = ctx?.RelevantTimestampUtc is not null
            ? $" Last record update was {ctx.RelevantTimestampUtc.Value:O}."
            : string.Empty;

        ex.RootCause = string.IsNullOrWhiteSpace(ex.RootCause)
            ? $"Parcel {label} (ID: {ex.EntityId}) currently has Status = Exception.{updatedNote}"
            : $"{ex.RootCause}{updatedNote}";

        ex.ImpactAssessment =
            $"Confirmed fact: Parcel {label} is marked Exception. " +
            "Potential impact: parcel may be blocked from normal sorting or loading until its exception state is resolved.";

        ex.RecommendedActions =
        [
            new ControlTowerActionDto
            {
                Title = "Inspect parcel in Parcel Management",
                Description = $"Open Parcel Management to review {label}, check its assignment, and update status once resolved.",
                Route = "/parcels",
                IsAdvisory = true
            },
            new ControlTowerActionDto
            {
                Title = "Review Conveyor Vision record",
                Description = "Verify parcel measurements and registration details if the exception relates to dimensions.",
                Route = "/conveyor-vision",
                IsAdvisory = true
            }
        ];
    }

    private static void EnrichMeasurementPending(
        ControlTowerExceptionDto ex,
        string label,
        ControlTowerExplanationContext? ctx)
    {
        if (string.IsNullOrWhiteSpace(ex.RootCause))
        {
            var ts = ctx?.RelevantTimestampUtc is not null
                ? $" UpdatedAtUtc is {ctx.RelevantTimestampUtc.Value:O} (last record update, not necessarily the measurement-status transition time)."
                : " UpdatedAtUtc exceeds the configured threshold (reflects last record update, not necessarily the exact transition time).";
            ex.RootCause = $"Parcel {label} (ID: {ex.EntityId}) is in PENDING or ESTIMATED measurement status.{ts}";
        }

        ex.ImpactAssessment =
            $"Confirmed fact: Parcel {label} does not yet have VERIFIED or MANUAL dimensions, so it is ineligible for 3D Load Planning. " +
            "Potential impact: parcel measurements may require review before it can be included in an automated loading plan.";

        ex.RecommendedActions =
        [
            new ControlTowerActionDto
            {
                Title = "Verify parcel measurements",
                Description = $"Open Conveyor Vision verification for {label} to confirm dimensions (m) and weight (kg).",
                Route = $"/conveyor-vision/verify?id={ex.EntityId}",
                IsAdvisory = true
            },
            new ControlTowerActionDto
            {
                Title = "Open Conveyor Vision overview",
                Description = "Review all pending and estimated measurement records in Conveyor Vision.",
                Route = "/conveyor-vision",
                IsAdvisory = true
            }
        ];
    }

    private static void EnrichUnassignedParcel(
        ControlTowerExceptionDto ex,
        string label,
        ControlTowerExplanationContext? ctx)
    {
        if (string.IsNullOrWhiteSpace(ex.RootCause))
        {
            var ts = ctx?.RelevantTimestampUtc is not null
                ? $" CreatedAtUtc is {ctx.RelevantTimestampUtc.Value:O}."
                : string.Empty;
            ex.RootCause = $"Parcel {label} (ID: {ex.EntityId}) has verified/manual measurements and TruckId = null.{ts}";
        }

        ex.ImpactAssessment =
            $"Confirmed fact: Parcel {label} has no truck assignment despite being eligible for load planning. " +
            "Potential impact: parcel may remain unscheduled until assigned to a truck or loading plan.";

        ex.RecommendedActions =
        [
            new ControlTowerActionDto
            {
                Title = "Plan load in 3D Load Planner",
                Description = $"Select an available truck and include {label} in a new loading plan.",
                Route = "/load-planner",
                IsAdvisory = true
            },
            new ControlTowerActionDto
            {
                Title = "Assign truck in Parcel Management",
                Description = "Inspect parcel details or assign a truck directly if needed.",
                Route = "/parcels",
                IsAdvisory = true
            }
        ];
    }

    private static void EnrichUnplacedParcels(
        ControlTowerExceptionDto ex,
        string label,
        ControlTowerExplanationContext? ctx)
    {
        if (string.IsNullOrWhiteSpace(ex.RootCause))
        {
            var countText = ctx?.UnplacedCount is not null ? $"{ctx.UnplacedCount}" : "one or more";
            var reasons = ctx?.UnplacedReasons is { Count: > 0 }
                ? string.Join(", ", ctx.UnplacedReasons.Distinct(StringComparer.OrdinalIgnoreCase))
                : "Unspecified";
            ex.RootCause = $"Loading plan {label} (ID: {ex.EntityId}) recorded {countText} unplaced parcel(s). Reported reasons: {reasons}.";
        }

        ex.ImpactAssessment =
            $"Confirmed fact: Unplaced parcel(s) in loading plan {label} could not fit or exceeded constraints in the selected truck. " +
            "Potential impact: those parcels remain unassigned in this plan and require an alternative truck or plan adjustment.";

        ex.RecommendedActions =
        [
            new ControlTowerActionDto
            {
                Title = "Review unplaced reasons in 3D Load Planner",
                Description = "Inspect the unplaced parcel manifest or generate a new loading plan using a larger/secondary truck.",
                Route = "/load-planner",
                IsAdvisory = true
            },
            new ControlTowerActionDto
            {
                Title = "Check available trucks",
                Description = "Review fleet capacities and availability in Truck Management.",
                Route = "/trucks",
                IsAdvisory = true
            }
        ];
    }

    private static void EnrichTruckCapacityRisk(
        ControlTowerExceptionDto ex,
        string label,
        ControlTowerExplanationContext? ctx)
    {
        var isCritical = ex.Severity == ControlTowerSeverity.Critical;

        if (string.IsNullOrWhiteSpace(ex.RootCause))
        {
            var weightDetail = ctx?.WeightKg is not null && ctx.MaxWeightCapacityKg is not null
                ? $" Assigned weight is {ctx.WeightKg:0.##} kg against {ctx.MaxWeightCapacityKg:0.##} kg max capacity."
                : string.Empty;
            ex.RootCause = $"Truck {label} (ID: {ex.EntityId}) triggered capacity risk ({ex.Severity}).{weightDetail}";
        }

        ex.ImpactAssessment = isCritical
            ? $"Confirmed fact: Assigned parcel weight on truck {label} exceeds its MaxWeightCapacity. " +
              "Potential impact: risk of exceeding permitted loading capacity and blocking loading-plan confirmation."
            : $"Confirmed fact: Truck {label} utilization meets or exceeds the configured high-utilization threshold. " +
              "Potential impact: limited remaining weight or volume headroom for additional parcels.";

        ex.RecommendedActions =
        [
            new ControlTowerActionDto
            {
                Title = "Review truck assignments",
                Description = isCritical
                    ? $"Inspect {label} in Truck Management and redistribute excess parcels to another available truck."
                    : $"Monitor remaining capacity on {label} in Truck Management before assigning more parcels.",
                Route = "/trucks",
                IsAdvisory = true
            },
            new ControlTowerActionDto
            {
                Title = "Re-optimize in 3D Load Planner",
                Description = "Generate an updated loading plan to balance weight and volume across available trucks.",
                Route = "/load-planner",
                IsAdvisory = true
            }
        ];
    }

    private static void EnrichTruckMaintenanceConflict(
        ControlTowerExceptionDto ex,
        string label)
    {
        if (string.IsNullOrWhiteSpace(ex.RootCause))
        {
            ex.RootCause = $"Truck {label} (ID: {ex.EntityId}) has Status = Maintenance while still linked to assigned parcels or active Draft/Confirmed loading plans.";
        }

        ex.ImpactAssessment =
            $"Confirmed fact: Truck {label} is marked for Maintenance while holding active operational assignments or loading plans. " +
            "Potential impact: assigned parcels and plans cannot be reliably loaded or dispatched on this vehicle while it remains in Maintenance.";

        ex.RecommendedActions =
        [
            new ControlTowerActionDto
            {
                Title = "Inspect truck status and assignments",
                Description = $"Review {label} in Truck Management to reassign parcels or update truck availability if maintenance is complete.",
                Route = "/trucks",
                IsAdvisory = true
            },
            new ControlTowerActionDto
            {
                Title = "Re-plan affected parcels",
                Description = "Generate a new loading plan on an Available truck in 3D Load Planner.",
                Route = "/load-planner",
                IsAdvisory = true
            }
        ];
    }

    private static void EnrichStaleLoadingPlan(
        ControlTowerExceptionDto ex,
        string label,
        ControlTowerExplanationContext? ctx)
    {
        if (string.IsNullOrWhiteSpace(ex.RootCause))
        {
            var ts = ctx?.RelevantTimestampUtc is not null
                ? $" UpdatedAtUtc is {ctx.RelevantTimestampUtc.Value:O} (reflects last plan modification, not a dedicated status-transition audit log)."
                : " UpdatedAtUtc exceeds the configured threshold (reflects last plan modification, not a dedicated status-transition audit log).";
            ex.RootCause = $"Loading plan {label} (ID: {ex.EntityId}) remains in Draft or Confirmed status.{ts}";
        }

        ex.ImpactAssessment =
            $"Confirmed fact: Loading plan {label} has not been updated or transitioned to Dispatched since its last UpdatedAtUtc timestamp. " +
            "Potential impact: stale Draft plans may hold outdated parcel selections, and un-dispatched Confirmed plans may require review.";

        ex.RecommendedActions =
        [
            new ControlTowerActionDto
            {
                Title = "Review plan in 3D Load Planner",
                Description = $"Open {label} in 3D Load Planner to confirm, update, or delete the stale draft.",
                Route = "/load-planner",
                IsAdvisory = true
            }
        ];
    }

    private static void EnrichActiveRouteWithUnplacedParcels(ControlTowerExceptionDto ex, string label)
    {
        ex.ImpactAssessment =
            $"Confirmed fact: Active route {label} has non-delivered parcels on open stops that are not placed in a Confirmed or Dispatched loading plan. " +
            "Potential impact: route dispatch or LIFO unloading order may be incomplete until these parcels are packed.";
        ex.RecommendedActions =
        [
            new ControlTowerActionDto
            {
                Title = "Plan route cargo in 3D Load Planner",
                Description = $"Generate and confirm a route-aware LIFO loading plan for route {label}.",
                Route = "/load-planner",
                IsAdvisory = true
            },
            new ControlTowerActionDto
            {
                Title = "Inspect route stops",
                Description = $"Verify stop and parcel assignments for route {label} in Fleet & Routes.",
                Route = "/routes",
                IsAdvisory = true
            }
        ];
    }

    private static void EnrichRouteLoadingPlanMismatch(ControlTowerExceptionDto ex, string label)
    {
        ex.ImpactAssessment =
            $"Confirmed fact: Route {label} is linked to a Confirmed/Dispatched loading plan whose truck or placed parcels conflict with the route definition. " +
            "Potential impact: truck dispatch or stop unloading sequence may fail validation or misroute cargo.";
        ex.RecommendedActions =
        [
            new ControlTowerActionDto
            {
                Title = "Reconcile loading plan in 3D Load Planner",
                Description = $"Verify truck and parcel assignments for plans linked to route {label}.",
                Route = "/load-planner",
                IsAdvisory = true
            },
            new ControlTowerActionDto
            {
                Title = "Review route in Fleet & Routes",
                Description = $"Check the assigned truck and stops for route {label}.",
                Route = "/routes",
                IsAdvisory = true
            }
        ];
    }

    private static void EnrichRouteStopSequenceBlock(ControlTowerExceptionDto ex, string label)
    {
        ex.ImpactAssessment =
            $"Confirmed fact: Stop progression on route {label} bypassed an earlier Pending stop that was neither Completed nor explicitly Skipped. " +
            "Potential impact: physical LIFO unloading order and delivery sequence tracking may be out of sync.";
        ex.RecommendedActions =
        [
            new ControlTowerActionDto
            {
                Title = "Resolve stop sequence in Fleet & Routes",
                Description = $"Complete or explicitly skip preceding pending stops on route {label}.",
                Route = "/routes",
                IsAdvisory = true
            }
        ];
    }

    private static void EnrichRouteExecutionRisk(ControlTowerExceptionDto ex, string label)
    {
        ex.ImpactAssessment =
            $"Confirmed fact: Route {label} exhibits a status mismatch between route state, stop statuses, and parcel delivery progress. " +
            "Potential impact: fleet availability or delivery reporting may be inaccurate until reconciled.";
        ex.RecommendedActions =
        [
            new ControlTowerActionDto
            {
                Title = "Inspect route execution in Fleet & Routes",
                Description = $"Review route and stop statuses for {label}.",
                Route = "/routes",
                IsAdvisory = true
            },
            new ControlTowerActionDto
            {
                Title = "Check parcel delivery statuses",
                Description = "Verify parcel statuses in Parcel Management.",
                Route = "/parcels",
                IsAdvisory = true
            }
        ];
    }

    private static void EnrichActiveOperationalAlert(ControlTowerExceptionDto ex, string label)
    {
        ex.ImpactAssessment =
            $"Confirmed fact: Persistent operational alert {label} remains active ({ex.Summary}). " +
            "Potential impact: unresolved operational alerts may block downstream loading or delivery workflows.";
        ex.RecommendedActions =
        [
            new ControlTowerActionDto
            {
                Title = "Open alert details",
                Description = $"Acknowledge, investigate, or resolve alert {label} in Operational Alerts.",
                Route = string.IsNullOrWhiteSpace(ex.RelatedRoute) ? "/alerts" : ex.RelatedRoute,
                IsAdvisory = true
            }
        ];
    }
}
