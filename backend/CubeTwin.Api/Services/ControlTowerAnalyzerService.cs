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
        public const string ActiveRouteWithUnplacedParcels = "ACTIVE_ROUTE_WITH_UNPLACED_PARCELS";
        public const string RouteLoadingPlanMismatch = "ROUTE_LOADING_PLAN_MISMATCH";
        public const string RouteStopSequenceBlock = "ROUTE_STOP_SEQUENCE_BLOCK";
        public const string RouteExecutionRisk = "ROUTE_EXECUTION_RISK";
        public const string ActiveOperationalAlert = "ACTIVE_OPERATIONAL_ALERT";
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
        var loadingPlans = await _db.LoadingPlans
            .AsNoTracking()
            .Include(lp => lp.Items)
            .ToListAsync(ct);
        var routes = await _db.Routes
            .AsNoTracking()
            .Include(r => r.Stops)
            .ThenInclude(s => s.StopParcels)
            .AsSplitQuery()
            .ToListAsync(ct);
        var activeAlerts = await _db.Alerts
            .AsNoTracking()
            .Where(a => a.Status != AlertStatus.Resolved && a.Status != AlertStatus.Dismissed)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(ct);
        return new ControlTowerOperationalSnapshot(parcels, trucks, loadingPlans, routes, activeAlerts);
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

        var routes = await _db.Routes
            .AsNoTracking()
            .Include(r => r.Stops)
            .ThenInclude(s => s.StopParcels)
            .AsSplitQuery()
            .ToListAsync(ct);

        var activeAlerts = await _db.Alerts
            .AsNoTracking()
            .Where(a => a.Status != AlertStatus.Resolved && a.Status != AlertStatus.Dismissed)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(ct);

        var parcelsById = parcels.ToDictionary(p => p.Id);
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
        EvaluateRouteRules(routes, parcelsById, trucksById, loadingPlans, nowUtc, AddException);
        EvaluateAlertCorrelation(activeAlerts, exceptions, nowUtc, AddException);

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

    private static void EvaluateRouteRules(
        List<CubeTwin.Api.Models.Route> routes,
        Dictionary<Guid, Parcel> parcelsById,
        Dictionary<Guid, Truck> trucksById,
        List<LoadingPlan> loadingPlans,
        DateTime nowUtc,
        Action<ControlTowerExceptionDto> emit)
    {
        var activeConfirmedOrDispatchedPlans = loadingPlans
            .Where(lp => lp.Status is LoadingPlanStatus.Confirmed or LoadingPlanStatus.Dispatched)
            .ToList();

        foreach (var route in routes)
        {
            var routeCode = string.IsNullOrWhiteSpace(route.RouteCode)
                ? route.Id.ToString()[..8]
                : route.RouteCode;
            var truckCode = trucksById.TryGetValue(route.TruckId, out var truck) && !string.IsNullOrWhiteSpace(truck.TruckCode)
                ? truck.TruckCode
                : route.TruckId.ToString()[..8];

            var orderedStops = (route.Stops ?? [])
                .OrderBy(s => s.SequenceNumber)
                .ToList();

            if (route.Status is RouteStatus.Planned or RouteStatus.InProgress)
            {
                // 1. ACTIVE_ROUTE_WITH_UNPLACED_PARCELS (exclude Completed/Skipped stops and Delivered parcels)
                var validRoutePlans = activeConfirmedOrDispatchedPlans
                    .Where(lp => lp.TruckId == route.TruckId && (lp.RouteId == null || lp.RouteId == route.Id))
                    .ToList();
                var placedParcelIds = validRoutePlans
                    .SelectMany(lp => lp.Items ?? [])
                    .Where(i => i.IsPlaced)
                    .Select(i => i.ParcelId)
                    .ToHashSet();

                var unplacedRouteParcels = new List<string>();
                foreach (var stop in orderedStops.Where(s => s.Status is RouteStopStatus.Pending or RouteStopStatus.Arrived))
                {
                    foreach (var sp in stop.StopParcels ?? [])
                    {
                        if (!parcelsById.TryGetValue(sp.ParcelId, out var parcel))
                            continue;
                        if (parcel.Status == ParcelStatus.Delivered)
                            continue;
                        if (!placedParcelIds.Contains(sp.ParcelId))
                        {
                            unplacedRouteParcels.Add($"{parcel.TrackingNumber} (Stop #{stop.SequenceNumber})");
                        }
                    }
                }

                if (unplacedRouteParcels.Count > 0)
                {
                    emit(new ControlTowerExceptionDto
                    {
                        RuleCode = RuleCodes.ActiveRouteWithUnplacedParcels,
                        Severity = route.Status == RouteStatus.InProgress
                            ? ControlTowerSeverity.High
                            : ControlTowerSeverity.Warning,
                        Category = "Route Operations",
                        EntityType = "Route",
                        EntityId = route.Id,
                        EntityDisplayName = routeCode,
                        Summary = $"Active {route.Status} route {routeCode} ({truckCode}) has {unplacedRouteParcels.Count} parcel(s) not placed in a Confirmed/Dispatched loading plan.",
                        RootCause = $"Open stops on route {routeCode} contain unplaced non-delivered parcels: {string.Join(", ", unplacedRouteParcels.Take(5))}.",
                        RecommendedAction = "Generate and confirm a route-aware 3D loading plan in 3D Load Planner.",
                        DetectedAtUtc = nowUtc,
                        RelatedModule = "Fleet & Routes",
                        RelatedRoute = "/routes"
                    });
                }

                // 2. ROUTE_LOADING_PLAN_MISMATCH (only Confirmed/Dispatched plans explicitly linked to this RouteId)
                var routeParcelSet = orderedStops
                    .SelectMany(s => s.StopParcels ?? [])
                    .Select(sp => sp.ParcelId)
                    .ToHashSet();

                var linkedActivePlans = activeConfirmedOrDispatchedPlans
                    .Where(lp => lp.RouteId == route.Id)
                    .ToList();

                var mismatchDetails = new List<string>();
                var hasTruckMismatch = false;
                foreach (var lp in linkedActivePlans)
                {
                    if (lp.TruckId != route.TruckId)
                    {
                        hasTruckMismatch = true;
                        var planTruckCode = trucksById.TryGetValue(lp.TruckId, out var pt) ? pt.TruckCode : lp.TruckId.ToString()[..8];
                        mismatchDetails.Add($"Plan {lp.PlanCode} targets truck {planTruckCode} instead of route truck {truckCode}");
                    }

                    if (orderedStops.Count > 0)
                    {
                        var offRouteCount = (lp.Items ?? [])
                            .Count(i => i.IsPlaced && !routeParcelSet.Contains(i.ParcelId));
                        if (offRouteCount > 0)
                        {
                            mismatchDetails.Add($"Plan {lp.PlanCode} places {offRouteCount} parcel(s) not assigned to route {routeCode}");
                        }
                    }
                }

                if (mismatchDetails.Count > 0)
                {
                    emit(new ControlTowerExceptionDto
                    {
                        RuleCode = RuleCodes.RouteLoadingPlanMismatch,
                        Severity = hasTruckMismatch ? ControlTowerSeverity.Critical : ControlTowerSeverity.High,
                        Category = "Route Operations",
                        EntityType = "Route",
                        EntityId = route.Id,
                        EntityDisplayName = routeCode,
                        Summary = $"Route {routeCode} has loading plan mismatch(es): {string.Join("; ", mismatchDetails)}.",
                        RootCause = string.Join("; ", mismatchDetails) + ".",
                        RecommendedAction = "Review route-to-truck and loading plan parcel assignments in 3D Load Planner and Fleet & Routes.",
                        DetectedAtUtc = nowUtc,
                        RelatedModule = "3D Load Planner",
                        RelatedRoute = "/load-planner"
                    });
                }

                // 3. ROUTE_STOP_SEQUENCE_BLOCK (preceding stops must be Completed or Skipped)
                RouteStop? firstPending = null;
                RouteStop? blockedByLater = null;
                foreach (var stop in orderedStops)
                {
                    if (stop.Status == RouteStopStatus.Pending && firstPending is null)
                    {
                        firstPending = stop;
                    }
                    else if (firstPending is not null && stop.Status is RouteStopStatus.Arrived or RouteStopStatus.Completed)
                    {
                        blockedByLater = stop;
                        break;
                    }
                }

                if (firstPending is not null && blockedByLater is not null)
                {
                    emit(new ControlTowerExceptionDto
                    {
                        RuleCode = RuleCodes.RouteStopSequenceBlock,
                        Severity = blockedByLater.Status == RouteStopStatus.Completed
                            ? ControlTowerSeverity.High
                            : ControlTowerSeverity.Warning,
                        Category = "Route Operations",
                        EntityType = "Route",
                        EntityId = route.Id,
                        EntityDisplayName = routeCode,
                        Summary = $"Route {routeCode} stop #{blockedByLater.SequenceNumber} ({blockedByLater.StopName}) is {blockedByLater.Status} while preceding stop #{firstPending.SequenceNumber} ({firstPending.StopName}) is still Pending.",
                        RootCause = $"Stop #{firstPending.SequenceNumber} has not been Completed or explicitly Skipped before stop #{blockedByLater.SequenceNumber} progressed to {blockedByLater.Status}.",
                        RecommendedAction = "Complete or explicitly skip preceding pending stops in Fleet & Routes before advancing later stops.",
                        DetectedAtUtc = nowUtc,
                        RelatedModule = "Fleet & Routes",
                        RelatedRoute = "/routes"
                    });
                }
            }

            // 4. ROUTE_EXECUTION_RISK (status vs stop/parcel execution inconsistencies)
            if (route.Status == RouteStatus.Planned)
            {
                var progressedStops = orderedStops
                    .Where(s => s.Status is RouteStopStatus.Arrived or RouteStopStatus.Completed or RouteStopStatus.Skipped)
                    .ToList();
                if (progressedStops.Count > 0)
                {
                    emit(new ControlTowerExceptionDto
                    {
                        RuleCode = RuleCodes.RouteExecutionRisk,
                        Severity = ControlTowerSeverity.Warning,
                        Category = "Route Operations",
                        EntityType = "Route",
                        EntityId = route.Id,
                        EntityDisplayName = routeCode,
                        Summary = $"Planned route {routeCode} already has {progressedStops.Count} stop(s) in Arrived/Completed/Skipped state.",
                        RootCause = $"Route {routeCode} status is still Planned, but stop progression has already begun.",
                        RecommendedAction = "Dispatch the route to InProgress or verify stop statuses in Fleet & Routes.",
                        DetectedAtUtc = nowUtc,
                        RelatedModule = "Fleet & Routes",
                        RelatedRoute = "/routes"
                    });
                }
            }
            else if (route.Status == RouteStatus.InProgress)
            {
                if (orderedStops.Count == 0 || orderedStops.All(s => s.Status is RouteStopStatus.Completed or RouteStopStatus.Skipped))
                {
                    emit(new ControlTowerExceptionDto
                    {
                        RuleCode = RuleCodes.RouteExecutionRisk,
                        Severity = ControlTowerSeverity.High,
                        Category = "Route Operations",
                        EntityType = "Route",
                        EntityId = route.Id,
                        EntityDisplayName = routeCode,
                        Summary = orderedStops.Count == 0
                            ? $"InProgress route {routeCode} has no route stops."
                            : $"InProgress route {routeCode} has all {orderedStops.Count} stop(s) Completed or Skipped, but route is not marked Completed.",
                        RootCause = orderedStops.Count == 0
                            ? $"Route {routeCode} is InProgress with 0 stops."
                            : $"All stops on InProgress route {routeCode} are finished.",
                        RecommendedAction = "Review and complete the route in Fleet & Routes.",
                        DetectedAtUtc = nowUtc,
                        RelatedModule = "Fleet & Routes",
                        RelatedRoute = "/routes"
                    });
                }
            }
            else if (route.Status == RouteStatus.Completed)
            {
                var openStops = orderedStops
                    .Count(s => s.Status is RouteStopStatus.Pending or RouteStopStatus.Arrived);
                var undeliveredParcels = orderedStops
                    .SelectMany(s => s.StopParcels ?? [])
                    .Count(sp => parcelsById.TryGetValue(sp.ParcelId, out var p) && p.Status != ParcelStatus.Delivered);

                if (openStops > 0 || undeliveredParcels > 0)
                {
                    emit(new ControlTowerExceptionDto
                    {
                        RuleCode = RuleCodes.RouteExecutionRisk,
                        Severity = ControlTowerSeverity.High,
                        Category = "Route Operations",
                        EntityType = "Route",
                        EntityId = route.Id,
                        EntityDisplayName = routeCode,
                        Summary = $"Completed route {routeCode} still has {openStops} open stop(s) and {undeliveredParcels} non-delivered parcel(s).",
                        RootCause = $"Route {routeCode} is marked Completed while open stops or non-delivered parcels remain linked.",
                        RecommendedAction = "Audit stop completion and parcel delivery statuses in Fleet & Routes and Parcel Management.",
                        DetectedAtUtc = nowUtc,
                        RelatedModule = "Fleet & Routes",
                        RelatedRoute = "/routes"
                    });
                }
            }
        }
    }

    private static void EvaluateAlertCorrelation(
        List<Alert> activeAlerts,
        List<ControlTowerExceptionDto> existingExceptions,
        DateTime nowUtc,
        Action<ControlTowerExceptionDto> emit)
    {
        foreach (var alert in activeAlerts)
        {
            var correlated = existingExceptions.FirstOrDefault(e =>
                (alert.ParcelId.HasValue && e.EntityType == "Parcel" && e.EntityId == alert.ParcelId.Value) ||
                (alert.TruckId.HasValue && e.EntityType == "Truck" && e.EntityId == alert.TruckId.Value) ||
                (alert.RouteId.HasValue && e.EntityType == "Route" && e.EntityId == alert.RouteId.Value));

            var alertTag = $"[Active Alert {alert.AlertCode} | {alert.Severity} | {alert.Status} | {alert.Category}/{alert.AlertType}]";
            if (correlated is not null)
            {
                if (!correlated.RootCause.Contains(alert.AlertCode, StringComparison.OrdinalIgnoreCase))
                {
                    correlated.RootCause = $"{correlated.RootCause} Correlated {alertTag}: {alert.Title}.";
                }
                continue;
            }

            var entityParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(alert.ParcelTrackingNumberSnapshot))
                entityParts.Add($"Parcel {alert.ParcelTrackingNumberSnapshot}");
            if (!string.IsNullOrWhiteSpace(alert.TruckCodeSnapshot))
                entityParts.Add($"Truck {alert.TruckCodeSnapshot}");
            if (!string.IsNullOrWhiteSpace(alert.RouteCodeSnapshot))
                entityParts.Add($"Route {alert.RouteCodeSnapshot}");
            if (!string.IsNullOrWhiteSpace(alert.RouteStopNameSnapshot))
                entityParts.Add($"Stop {alert.RouteStopNameSnapshot}");

            var contextText = entityParts.Count > 0 ? $" ({string.Join(", ", entityParts)})" : string.Empty;
            var severity = alert.Severity switch
            {
                AlertSeverity.Critical => ControlTowerSeverity.Critical,
                AlertSeverity.High => ControlTowerSeverity.High,
                AlertSeverity.Medium => ControlTowerSeverity.Warning,
                _ => ControlTowerSeverity.Info
            };

            emit(new ControlTowerExceptionDto
            {
                RuleCode = RuleCodes.ActiveOperationalAlert,
                Severity = severity,
                Category = alert.Category.ToString(),
                EntityType = "Alert",
                EntityId = alert.Id,
                EntityDisplayName = alert.AlertCode,
                Summary = $"{alert.Title}{contextText} [{alert.Status}]",
                RootCause = $"{alertTag} {alert.Message}",
                RecommendedAction = "Review and manage this active alert in Operational Alerts.",
                DetectedAtUtc = alert.CreatedAt.UtcDateTime,
                RelatedModule = "Operational Alerts",
                RelatedRoute = $"/alerts/{alert.Id}"
            });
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
