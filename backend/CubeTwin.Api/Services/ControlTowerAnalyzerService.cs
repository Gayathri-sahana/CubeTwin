using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Services;

public interface IControlTowerAnalyzerService
{
    Task<ControlTowerAnalysisResult> AnalyzeAsync(DateTime? asOfUtc = null, CancellationToken ct = default);
    Task<ControlTowerOperationalSnapshot> GetOperationalSnapshotAsync(CancellationToken ct = default);
}

public class ControlTowerAnalyzerService : IControlTowerAnalyzerService
{
    public static class RuleCodes
    {
        public const string ParcelException = "PARCEL_EXCEPTION";
        public const string MeasurementPending = "MEASUREMENT_PENDING";
        public const string UnassignedParcel = "UNASSIGNED_PARCEL";
        public const string UnplacedParcels = "UNPLACED_PARCELS";
        public const string TruckCapacityRisk = "TRUCK_CAPACITY_RISK";
        public const string TruckMaintenanceConflict = "TRUCK_MAINTENANCE_CONFLICT";
        public const string StaleLoadingPlan = "STALE_LOADING_PLAN";
    }

    private readonly CubeTwinDbContext _db;
    private readonly ControlTowerOptions _options;
    private readonly IControlTowerExplanationService _explanationService;

    public ControlTowerAnalyzerService(
        CubeTwinDbContext db,
        IOptions<ControlTowerOptions> options,
        IControlTowerExplanationService? explanationService = null)
    {
        _db = db;
        _options = options.Value;
        _explanationService = explanationService ?? new ControlTowerExplanationService();
    }

    public async Task<ControlTowerOperationalSnapshot> GetOperationalSnapshotAsync(
        CancellationToken ct = default)
    {
        var parcels = await _db.Parcels.AsNoTracking().ToListAsync(ct);
        var trucks = await _db.Trucks.AsNoTracking().ToListAsync(ct);
        var loadingPlans = await _db.LoadingPlans.AsNoTracking().Include(lp => lp.Items).ToListAsync(ct);
        return new ControlTowerOperationalSnapshot(parcels, trucks, loadingPlans);
    }

    public async Task<ControlTowerAnalysisResult> AnalyzeAsync(
        DateTime? asOfUtc = null,
        CancellationToken ct = default)
    {
        var nowUtc = asOfUtc.HasValue
            ? DateTime.SpecifyKind(asOfUtc.Value, DateTimeKind.Utc)
            : DateTime.UtcNow;

        var parcels = await _db.Parcels
            .AsNoTracking()
            .ToListAsync(ct);

        var trucks = await _db.Trucks
            .AsNoTracking()
            .ToListAsync(ct);

        var loadingPlans = await _db.LoadingPlans
            .AsNoTracking()
            .Include(lp => lp.Items)
            .ToListAsync(ct);

        var trucksById = trucks.ToDictionary(t => t.Id);

        var exceptions = new List<ControlTowerExceptionDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddException(ControlTowerExceptionDto item)
        {
            var key = $"{item.RuleCode}:{item.EntityType}:{item.EntityId}";
            if (seen.Add(key))
            {
                item.Id = key;
                _explanationService.EnrichException(item);
                exceptions.Add(item);
            }
        }

        EvaluateParcelRules(parcels, nowUtc, AddException);
        EvaluateTruckRules(trucks, parcels, loadingPlans, nowUtc, AddException);
        EvaluateLoadingPlanRules(loadingPlans, trucksById, nowUtc, AddException);

        var ordered = exceptions
            .OrderBy(e => e.Severity)
            .ThenByDescending(e => e.DetectedAtUtc)
            .ThenBy(e => e.EntityDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ControlTowerAnalysisResult
        {
            Summary = BuildSummary(ordered, nowUtc),
            Exceptions = ordered
        };
    }

    private void EvaluateParcelRules(
        List<Parcel> parcels,
        DateTime nowUtc,
        Action<ControlTowerExceptionDto> emit)
    {
        var pendingThreshold = TimeSpan.FromMinutes(Math.Max(0, _options.MeasurementPendingThresholdMinutes));
        var unassignedThreshold = TimeSpan.FromMinutes(Math.Max(0, _options.UnassignedParcelThresholdMinutes));

        foreach (var parcel in parcels)
        {
            var tracking = string.IsNullOrWhiteSpace(parcel.TrackingNumber)
                ? parcel.Id.ToString()[..8]
                : parcel.TrackingNumber;

            if (parcel.Status == ParcelStatus.Exception)
            {
                emit(new ControlTowerExceptionDto
                {
                    RuleCode = RuleCodes.ParcelException,
                    Severity = ControlTowerSeverity.Critical,
                    Category = "Parcel Operations",
                    EntityType = "Parcel",
                    EntityId = parcel.Id,
                    EntityDisplayName = tracking,
                    Summary = $"Parcel {tracking} is flagged with Exception status.",
                    RootCause = "Parcel operational status is set to Exception.",
                    RecommendedAction = "Inspect parcel record and resolve exception in Parcel Management.",
                    DetectedAtUtc = nowUtc,
                    RelatedModule = "Parcel Management",
                    RelatedRoute = "/parcels"
                });
            }

            if (parcel.MeasurementStatus is MeasurementStatus.PENDING or MeasurementStatus.ESTIMATED)
            {
                var updatedUtc = EnsureUtc(parcel.UpdatedAtUtc);
                var age = nowUtc - updatedUtc;
                if (age > pendingThreshold)
                {
                    emit(new ControlTowerExceptionDto
                    {
                        RuleCode = RuleCodes.MeasurementPending,
                        Severity = ControlTowerSeverity.Warning,
                        Category = "Conveyor Vision",
                        EntityType = "Parcel",
                        EntityId = parcel.Id,
                        EntityDisplayName = tracking,
                        Summary = $"Parcel {tracking} has remained in {parcel.MeasurementStatus} measurement status for {FormatDuration(age)}.",
                        RootCause = $"MeasurementStatus is {parcel.MeasurementStatus} and UpdatedAtUtc ({updatedUtc:O}) exceeds the {pendingThreshold.TotalMinutes:0} min threshold. Note: UpdatedAtUtc reflects the last record update, not necessarily the exact measurement-status transition time.",
                        RecommendedAction = "Verify and confirm dimensions in Conveyor Vision before load planning.",
                        DetectedAtUtc = nowUtc,
                        RelatedModule = "Conveyor Vision",
                        RelatedRoute = $"/conveyor-vision/verify?id={parcel.Id}"
                    });
                }
            }

            if (parcel.Status != ParcelStatus.Delivered
                && parcel.MeasurementStatus is MeasurementStatus.VERIFIED or MeasurementStatus.MANUAL
                && string.IsNullOrWhiteSpace(parcel.TruckId))
            {
                var createdUtc = EnsureUtc(parcel.CreatedAtUtc);
                var age = nowUtc - createdUtc;
                if (age > unassignedThreshold)
                {
                    emit(new ControlTowerExceptionDto
                    {
                        RuleCode = RuleCodes.UnassignedParcel,
                        Severity = ControlTowerSeverity.Warning,
                        Category = "Load Planning",
                        EntityType = "Parcel",
                        EntityId = parcel.Id,
                        EntityDisplayName = tracking,
                        Summary = $"Verified parcel {tracking} has been unassigned for {FormatDuration(age)}.",
                        RootCause = $"Parcel is {parcel.MeasurementStatus} with no TruckId assigned since CreatedAtUtc ({createdUtc:O}).",
                        RecommendedAction = "Include parcel in a 3D Load Planner run or assign it to an available truck.",
                        DetectedAtUtc = nowUtc,
                        RelatedModule = "3D Load Planner",
                        RelatedRoute = "/load-planner"
                    });
                }
            }
        }
    }

    private void EvaluateTruckRules(
        List<Truck> trucks,
        List<Parcel> parcels,
        List<LoadingPlan> loadingPlans,
        DateTime nowUtc,
        Action<ControlTowerExceptionDto> emit)
    {
        var parcelsByTruckCode = parcels
            .Where(p => !string.IsNullOrWhiteSpace(p.TruckId) && p.Status != ParcelStatus.Delivered)
            .GroupBy(p => p.TruckId!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var plansByTruckId = loadingPlans
            .GroupBy(lp => lp.TruckId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var highUtilThreshold = _options.TruckHighUtilizationThresholdPct;

        foreach (var truck in trucks)
        {
            var truckCode = string.IsNullOrWhiteSpace(truck.TruckCode)
                ? truck.Id.ToString()[..8]
                : truck.TruckCode;

            parcelsByTruckCode.TryGetValue(truckCode, out var assignedParcels);
            assignedParcels ??= [];

            plansByTruckId.TryGetValue(truck.Id, out var truckPlans);
            truckPlans ??= [];

            var activePlans = truckPlans
                .Where(lp => lp.Status is LoadingPlanStatus.Draft or LoadingPlanStatus.Confirmed)
                .ToList();

            var assignedWeightKg = assignedParcels.Sum(p => p.Weight);
            var weightPct = truck.MaxWeightCapacity > 0m
                ? (assignedWeightKg / truck.MaxWeightCapacity) * 100m
                : 0m;

            var maxPlanWeightPct = activePlans.Count > 0 ? activePlans.Max(p => p.WeightUtilizationPct) : 0m;
            var maxPlanVolumePct = activePlans.Count > 0 ? activePlans.Max(p => p.VolumeUtilizationPct) : 0m;

            if (truck.MaxWeightCapacity > 0m && assignedWeightKg > truck.MaxWeightCapacity)
            {
                emit(new ControlTowerExceptionDto
                {
                    RuleCode = RuleCodes.TruckCapacityRisk,
                    Severity = ControlTowerSeverity.Critical,
                    Category = "Fleet & Capacity",
                    EntityType = "Truck",
                    EntityId = truck.Id,
                    EntityDisplayName = truckCode,
                    Summary = $"Truck {truckCode} is over weight capacity ({assignedWeightKg:0.##} / {truck.MaxWeightCapacity:0.##} kg).",
                    RootCause = $"Assigned parcel weight ({assignedWeightKg:0.##} kg) exceeds MaxWeightCapacity ({truck.MaxWeightCapacity:0.##} kg).",
                    RecommendedAction = "Reassign excess parcels to another available truck or regenerate the loading plan.",
                    DetectedAtUtc = nowUtc,
                    RelatedModule = "Truck Management",
                    RelatedRoute = "/trucks"
                });
            }
            else if (weightPct >= highUtilThreshold
                     || maxPlanWeightPct >= highUtilThreshold
                     || maxPlanVolumePct >= highUtilThreshold)
            {
                var peakWeightPct = Math.Max(weightPct, maxPlanWeightPct);
                emit(new ControlTowerExceptionDto
                {
                    RuleCode = RuleCodes.TruckCapacityRisk,
                    Severity = ControlTowerSeverity.Warning,
                    Category = "Fleet & Capacity",
                    EntityType = "Truck",
                    EntityId = truck.Id,
                    EntityDisplayName = truckCode,
                    Summary = $"Truck {truckCode} is at high utilization (weight {peakWeightPct:0.#}%, volume {maxPlanVolumePct:0.#}%).",
                    RootCause = $"Truck utilization meets or exceeds the {highUtilThreshold:0.#}% threshold.",
                    RecommendedAction = "Monitor remaining capacity before assigning additional parcels.",
                    DetectedAtUtc = nowUtc,
                    RelatedModule = "Truck Management",
                    RelatedRoute = "/trucks"
                });
            }

            if (truck.Status == TruckStatus.Maintenance
                && (assignedParcels.Count > 0 || activePlans.Count > 0))
            {
                emit(new ControlTowerExceptionDto
                {
                    RuleCode = RuleCodes.TruckMaintenanceConflict,
                    Severity = ControlTowerSeverity.High,
                    Category = "Fleet & Capacity",
                    EntityType = "Truck",
                    EntityId = truck.Id,
                    EntityDisplayName = truckCode,
                    Summary = $"Truck {truckCode} is in Maintenance while having {assignedParcels.Count} assigned parcel(s) and {activePlans.Count} active loading plan(s).",
                    RootCause = "TruckStatus is Maintenance, but active parcel assignments or Draft/Confirmed loading plans remain linked to this truck.",
                    RecommendedAction = "Reassign parcels/plans to an Available truck or update truck status once maintenance completes.",
                    DetectedAtUtc = nowUtc,
                    RelatedModule = "Truck Management",
                    RelatedRoute = "/trucks"
                });
            }
        }
    }

    private void EvaluateLoadingPlanRules(
        List<LoadingPlan> loadingPlans,
        Dictionary<Guid, Truck> trucksById,
        DateTime nowUtc,
        Action<ControlTowerExceptionDto> emit)
    {
        var staleThreshold = TimeSpan.FromMinutes(Math.Max(0, _options.StaleLoadingPlanThresholdMinutes));

        foreach (var plan in loadingPlans)
        {
            var planCode = string.IsNullOrWhiteSpace(plan.PlanCode)
                ? plan.Id.ToString()[..8]
                : plan.PlanCode;
            var truckLabel = trucksById.TryGetValue(plan.TruckId, out var truck) && !string.IsNullOrWhiteSpace(truck.TruckCode)
                ? truck.TruckCode
                : plan.TruckId.ToString()[..8];

            if (plan.UnplacedCount > 0)
            {
                var reasons = (plan.Items ?? [])
                    .Where(i => !i.IsPlaced && !string.IsNullOrWhiteSpace(i.UnplacedReason))
                    .Select(i => i.UnplacedReason!.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var reasonsText = reasons.Count > 0
                    ? string.Join(", ", reasons)
                    : "Unspecified";

                emit(new ControlTowerExceptionDto
                {
                    RuleCode = RuleCodes.UnplacedParcels,
                    Severity = ControlTowerSeverity.High,
                    Category = "Load Planning",
                    EntityType = "LoadingPlan",
                    EntityId = plan.Id,
                    EntityDisplayName = planCode,
                    Summary = $"Loading plan {planCode} ({truckLabel}) has {plan.UnplacedCount} unplaced parcel(s).",
                    RootCause = $"UnplacedCount is {plan.UnplacedCount}. Reasons: {reasonsText}.",
                    RecommendedAction = "Review unplaced items in 3D Load Planner and assign them to an alternative truck.",
                    DetectedAtUtc = nowUtc,
                    RelatedModule = "3D Load Planner",
                    RelatedRoute = "/load-planner"
                });
            }

            if (plan.Status is LoadingPlanStatus.Draft or LoadingPlanStatus.Confirmed)
            {
                var updatedUtc = EnsureUtc(plan.UpdatedAtUtc);
                var age = nowUtc - updatedUtc;
                if (age > staleThreshold)
                {
                    emit(new ControlTowerExceptionDto
                    {
                        RuleCode = RuleCodes.StaleLoadingPlan,
                        Severity = ControlTowerSeverity.Warning,
                        Category = "Load Planning",
                        EntityType = "LoadingPlan",
                        EntityId = plan.Id,
                        EntityDisplayName = planCode,
                        Summary = $"Loading plan {planCode} has remained in {plan.Status} status for {FormatDuration(age)}.",
                        RootCause = $"Plan status is {plan.Status} and UpdatedAtUtc ({updatedUtc:O}) exceeds the {staleThreshold.TotalMinutes:0} min threshold. Note: UpdatedAtUtc reflects the last plan modification, not a dedicated status-transition audit log.",
                        RecommendedAction = plan.Status == LoadingPlanStatus.Draft
                            ? "Confirm or delete the stale draft plan in 3D Load Planner."
                            : "Dispatch or review the confirmed loading plan.",
                        DetectedAtUtc = nowUtc,
                        RelatedModule = "3D Load Planner",
                        RelatedRoute = "/load-planner"
                    });
                }
            }
        }
    }

    private static ControlTowerSummaryDto BuildSummary(
        List<ControlTowerExceptionDto> exceptions,
        DateTime analyzedAtUtc) => new()
    {
        TotalExceptions = exceptions.Count,
        CriticalCount = exceptions.Count(e => e.Severity == ControlTowerSeverity.Critical),
        HighCount = exceptions.Count(e => e.Severity == ControlTowerSeverity.High),
        WarningCount = exceptions.Count(e => e.Severity == ControlTowerSeverity.Warning),
        InfoCount = exceptions.Count(e => e.Severity == ControlTowerSeverity.Info),
        AffectedParcelCount = exceptions
            .Where(e => e.EntityType == "Parcel")
            .Select(e => e.EntityId)
            .Distinct()
            .Count(),
        AffectedTruckCount = exceptions
            .Where(e => e.EntityType == "Truck")
            .Select(e => e.EntityId)
            .Distinct()
            .Count(),
        AffectedLoadingPlanCount = exceptions
            .Where(e => e.EntityType == "LoadingPlan")
            .Select(e => e.EntityId)
            .Distinct()
            .Count(),
        AnalyzedAtUtc = analyzedAtUtc
    };

    private static DateTime EnsureUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc);

    private static string FormatDuration(TimeSpan span)
    {
        if (span.TotalDays >= 1)
            return $"{(int)span.TotalDays}d {span.Hours}h";
        if (span.TotalHours >= 1)
            return $"{(int)span.TotalHours}h {span.Minutes}m";
        return $"{Math.Max(1, (int)span.TotalMinutes)}m";
    }
}
