using System.Text.Json;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.Services;

public record ControlTowerOperationalSnapshot(
    List<Parcel> Parcels,
    List<Truck> Trucks,
    List<LoadingPlan> LoadingPlans,
    List<CubeTwin.Api.Models.Route>? Routes = null,
    List<Alert>? ActiveAlerts = null);

public class ControlTowerContextBuilder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public string BuildCompactJsonContext(
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalBriefDto brief,
        ControlTowerOperationalSnapshot? snapshot = null)
    {
        var payload = new
        {
            overallHealthStatus = brief.OverallHealthStatus,
            analyzedAtUtc = analysis.Summary.AnalyzedAtUtc,
            summary = new
            {
                analysis.Summary.TotalExceptions,
                analysis.Summary.CriticalCount,
                analysis.Summary.HighCount,
                analysis.Summary.WarningCount,
                analysis.Summary.InfoCount,
                analysis.Summary.AffectedParcelCount,
                analysis.Summary.AffectedTruckCount,
                analysis.Summary.AffectedLoadingPlanCount
            },
            mostAffectedAreas = brief.MostAffectedAreas,
            exceptions = analysis.Exceptions.Select(e => new
            {
                exceptionId = e.Id,
                ruleCode = e.RuleCode,
                severity = e.Severity.ToString(),
                category = e.Category,
                entityType = e.EntityType,
                entityId = e.EntityId.ToString(),
                entityDisplayName = e.EntityDisplayName,
                summary = e.Summary,
                rootCause = e.RootCause,
                impactAssessment = e.ImpactAssessment,
                recommendedActions = e.RecommendedActions.Select(a => new
                {
                    a.Title,
                    a.Route
                })
            }),
            fleetAndInventory = snapshot is null
                ? null
                : new
                {
                    parcelCount = snapshot.Parcels.Count,
                    parcels = snapshot.Parcels.Select(p => new
                    {
                        id = p.Id.ToString(),
                        trackingNumber = p.TrackingNumber,
                        status = p.Status.ToString(),
                        measurementStatus = p.MeasurementStatus.ToString(),
                        lengthM = p.Length,
                        widthM = p.Width,
                        heightM = p.Height,
                        weightKg = p.Weight,
                        volumeM3 = p.VolumeM3,
                        fragile = p.Fragile,
                        truckId = p.TruckId
                    }),
                    truckCount = snapshot.Trucks.Count,
                    trucks = snapshot.Trucks.Select(t => new
                    {
                        id = t.Id.ToString(),
                        truckCode = t.TruckCode,
                        status = t.Status.ToString(),
                        lengthM = t.Length,
                        widthM = t.Width,
                        heightM = t.Height,
                        maxWeightCapacityKg = t.MaxWeightCapacity,
                        assignedWeightKg = snapshot.Parcels
                            .Where(p => string.Equals(p.TruckId, t.TruckCode, StringComparison.OrdinalIgnoreCase)
                                        && p.Status != ParcelStatus.Delivered)
                            .Sum(p => p.Weight)
                    }),
                    loadingPlanCount = snapshot.LoadingPlans.Count,
                    loadingPlans = snapshot.LoadingPlans.Select(lp => new
                    {
                        id = lp.Id.ToString(),
                        planCode = lp.PlanCode,
                        status = lp.Status.ToString(),
                        truckId = lp.TruckId.ToString(),
                        routeId = lp.RouteId?.ToString(),
                        parcelCount = lp.ParcelCount,
                        unplacedCount = lp.UnplacedCount,
                        weightUtilizationPct = lp.WeightUtilizationPct,
                        volumeUtilizationPct = lp.VolumeUtilizationPct,
                        routeStopSequences = lp.Items
                            .Where(i => i.RouteStopSequence.HasValue)
                            .Select(i => i.RouteStopSequence!.Value)
                            .Distinct()
                            .OrderBy(s => s)
                            .ToList()
                    }),
                    routeCount = (snapshot.Routes ?? []).Count,
                    routes = (snapshot.Routes ?? []).Select(r => new
                    {
                        id = r.Id.ToString(),
                        routeCode = r.RouteCode,
                        routeName = r.RouteName,
                        truckId = r.TruckId.ToString(),
                        status = r.Status.ToString(),
                        stopCount = r.Stops.Count,
                        stops = r.Stops
                            .OrderBy(s => s.SequenceNumber)
                            .Select(s => new
                            {
                                id = s.Id.ToString(),
                                sequenceNumber = s.SequenceNumber,
                                stopName = s.StopName,
                                destination = s.Destination,
                                status = s.Status.ToString(),
                                parcelIds = s.StopParcels
                                    .Select(sp => sp.ParcelId.ToString())
                                    .ToList()
                            })
                    }),
                    activeAlertCount = (snapshot.ActiveAlerts ?? []).Count,
                    activeAlerts = (snapshot.ActiveAlerts ?? []).Select(a => new
                    {
                        id = a.Id.ToString(),
                        alertCode = a.AlertCode,
                        category = a.Category.ToString(),
                        alertType = a.AlertType.ToString(),
                        severity = a.Severity.ToString(),
                        status = a.Status.ToString(),
                        title = a.Title,
                        parcelTrackingNumber = a.ParcelTrackingNumberSnapshot,
                        truckCode = a.TruckCodeSnapshot,
                        routeCode = a.RouteCodeSnapshot,
                        routeStopName = a.RouteStopNameSnapshot,
                        escalationLevel = a.EscalationLevel,
                        createdAtUtc = a.CreatedAt.UtcDateTime
                    })
                }
        };

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    public string BuildSingleExceptionContext(
        ControlTowerExceptionDto exception,
        ControlTowerAnalysisResult analysis,
        ControlTowerOperationalSnapshot? snapshot = null)
    {
        var related = analysis.Exceptions
            .Where(e => e.Id != exception.Id &&
                        (e.EntityId == exception.EntityId ||
                         string.Equals(e.Category, exception.Category, StringComparison.OrdinalIgnoreCase)))
            .Select(e => new
            {
                exceptionId = e.Id,
                ruleCode = e.RuleCode,
                severity = e.Severity.ToString(),
                entityId = e.EntityId.ToString(),
                entityDisplayName = e.EntityDisplayName,
                summary = e.Summary
            });

        var payload = new
        {
            targetException = new
            {
                exceptionId = exception.Id,
                ruleCode = exception.RuleCode,
                severity = exception.Severity.ToString(),
                category = exception.Category,
                entityType = exception.EntityType,
                entityId = exception.EntityId.ToString(),
                entityDisplayName = exception.EntityDisplayName,
                summary = exception.Summary,
                rootCause = exception.RootCause,
                impactAssessment = exception.ImpactAssessment,
                detectedAtUtc = exception.DetectedAtUtc,
                relatedModule = exception.RelatedModule,
                relatedRoute = exception.RelatedRoute,
                recommendedActions = exception.RecommendedActions
            },
            relatedExceptions = related,
            entityDetails = snapshot is null
                ? null
                : BuildEntitySnapshot(exception, snapshot)
        };

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static object? BuildEntitySnapshot(
        ControlTowerExceptionDto exception,
        ControlTowerOperationalSnapshot snapshot)
    {
        if (string.Equals(exception.EntityType, "Parcel", StringComparison.OrdinalIgnoreCase))
        {
            var p = snapshot.Parcels.FirstOrDefault(x => x.Id == exception.EntityId);
            if (p is null) return null;
            return new
            {
                id = p.Id.ToString(),
                p.TrackingNumber,
                status = p.Status.ToString(),
                measurementStatus = p.MeasurementStatus.ToString(),
                lengthM = p.Length,
                widthM = p.Width,
                heightM = p.Height,
                weightKg = p.Weight,
                p.VolumeM3,
                p.Fragile,
                p.TruckId,
                p.CreatedAtUtc,
                p.UpdatedAtUtc
            };
        }

        if (string.Equals(exception.EntityType, "Truck", StringComparison.OrdinalIgnoreCase))
        {
            var t = snapshot.Trucks.FirstOrDefault(x => x.Id == exception.EntityId);
            if (t is null) return null;
            var assigned = snapshot.Parcels
                .Where(p => string.Equals(p.TruckId, t.TruckCode, StringComparison.OrdinalIgnoreCase)
                    && p.Status != ParcelStatus.Delivered)
                .ToList();
            return new
            {
                id = t.Id.ToString(),
                t.TruckCode,
                status = t.Status.ToString(),
                t.Length,
                t.Width,
                t.Height,
                t.MaxWeightCapacity,
                assignedParcelCount = assigned.Count,
                assignedWeightKg = assigned.Sum(x => x.Weight)
            };
        }

        if (string.Equals(exception.EntityType, "LoadingPlan", StringComparison.OrdinalIgnoreCase))
        {
            var lp = snapshot.LoadingPlans.FirstOrDefault(x => x.Id == exception.EntityId);
            if (lp is null) return null;
            return new
            {
                id = lp.Id.ToString(),
                lp.PlanCode,
                status = lp.Status.ToString(),
                routeId = lp.RouteId?.ToString(),
                lp.ParcelCount,
                lp.UnplacedCount,
                lp.TotalWeightKg,
                lp.MaxWeightCapacityKg,
                lp.WeightUtilizationPct,
                lp.VolumeUtilizationPct,
                lp.CreatedAtUtc,
                lp.UpdatedAtUtc
            };
        }

        return null;
    }
}
