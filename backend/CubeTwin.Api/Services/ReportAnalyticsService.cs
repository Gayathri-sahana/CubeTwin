using System.Globalization;
using System.Text;
using System.Text.Json;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CubeTwin.Api.Services;

public class ReportAnalyticsService : IReportAnalyticsService
{
    private readonly CubeTwinDbContext _db;

    public ReportAnalyticsService(CubeTwinDbContext db)
    {
        _db = db;
    }

    public async Task<ReportSummaryResponse> GetSummaryAsync(
        DateTime? from,
        DateTime? to,
        CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = NormalizeAndValidateRange(from, to);

        var parcels = await QueryParcels(fromUtc, toUtc).ToListAsync(ct);
        var trucks = await _db.Trucks.AsNoTracking().ToListAsync(ct);

        // Active fleet weight reflects all currently non-delivered parcels assigned to trucks
        var activeTruckWeights = await _db.Parcels
            .AsNoTracking()
            .Where(p => !string.IsNullOrWhiteSpace(p.TruckId) && p.Status != ParcelStatus.Delivered)
            .GroupBy(p => p.TruckId!)
            .Select(g => new { TruckCode = g.Key, WeightKg = g.Sum(p => p.Weight) })
            .ToListAsync(ct);

        var activeWeightByTruck = activeTruckWeights.ToDictionary(
            x => x.TruckCode.Trim(),
            x => x.WeightKg,
            StringComparer.OrdinalIgnoreCase);

        var totalCapacityKg = trucks.Sum(t => t.MaxWeightCapacity);
        var totalActiveAssignedWeightKg = trucks.Sum(t =>
            activeWeightByTruck.TryGetValue(t.TruckCode.Trim(), out var w) ? w : 0m);

        var plans = await QueryConfirmedOrDispatchedPlans(fromUtc, toUtc).ToListAsync(ct);
        var routes = await QueryRoutes(fromUtc, toUtc)
            .Include(r => r.Stops)
            .AsSplitQuery()
            .ToListAsync(ct);
        var alerts = await QueryAlerts(fromUtc, toUtc).ToListAsync(ct);

        var totalParcels = parcels.Count;
        var deliveredParcels = parcels.Count(p => p.Status == ParcelStatus.Delivered);
        var exceptionParcels = parcels.Count(p => p.Status == ParcelStatus.Exception);

        var imageParcels = parcels.Where(p => p.RegistrationMethod == RegistrationMethod.IMAGE).ToList();
        var verifiedImageParcels = imageParcels.Count(p => p.MeasurementStatus == MeasurementStatus.VERIFIED);
        var scoredConfidence = imageParcels
            .Where(p => p.ConfidenceScore.HasValue)
            .Select(p => p.ConfidenceScore!.Value)
            .ToList();

        var totalPlanItems = plans.Sum(p => p.ParcelCount + p.UnplacedCount);
        var totalPlacedItems = plans.Sum(p => p.ParcelCount);

        var nonCancelledRoutes = routes.Where(r => r.Status != RouteStatus.Cancelled).ToList();
        var completedRoutes = nonCancelledRoutes.Count(r => r.Status == RouteStatus.Completed);
        var cancelledRoutes = routes.Count(r => r.Status == RouteStatus.Cancelled);

        var allStops = nonCancelledRoutes.SelectMany(r => r.Stops ?? []).ToList();
        var completedStops = allStops.Count(s => s.Status == RouteStopStatus.Completed);
        var skippedStops = allStops.Count(s => s.Status == RouteStopStatus.Skipped);
        var pendingStops = allStops.Count(s => s.Status == RouteStopStatus.Pending);
        var arrivedStops = allStops.Count(s => s.Status == RouteStopStatus.Arrived);
        var timedStops = allStops.Where(s => s.EstimatedArrival.HasValue && s.ActualArrival.HasValue).ToList();
        var onTimeStops = timedStops.Count(s => s.ActualArrival!.Value <= s.EstimatedArrival!.Value);

        var activeAlerts = alerts.Count(a => a.Status != AlertStatus.Resolved && a.Status != AlertStatus.Dismissed);
        var resolvedAlertsList = alerts.Where(a => a.Status == AlertStatus.Resolved).ToList();
        var dismissedAlerts = alerts.Count(a => a.Status == AlertStatus.Dismissed);
        var mttrDurations = resolvedAlertsList
            .Where(a => a.ResolvedAt.HasValue && a.ResolvedAt.Value >= a.CreatedAt)
            .Select(a => (a.ResolvedAt!.Value - a.CreatedAt).TotalMinutes)
            .ToList();

        return new ReportSummaryResponse
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            GeneratedAtUtc = DateTime.UtcNow,
            TotalParcels = totalParcels,
            DeliveredParcels = deliveredParcels,
            ExceptionParcels = exceptionParcels,
            DeliveryCompletionRatePct = SafePct(deliveredParcels, totalParcels),
            DeliveryExceptionRatePct = SafePct(exceptionParcels, totalParcels),
            TotalTrucks = trucks.Count,
            AvailableTrucks = trucks.Count(t => t.Status == TruckStatus.Available),
            MaintenanceTrucks = trucks.Count(t => t.Status == TruckStatus.Maintenance),
            TotalFleetWeightCapacityKg = totalCapacityKg,
            ActiveAssignedWeightKg = totalActiveAssignedWeightKg,
            FleetWeightUtilizationPct = SafePct(totalActiveAssignedWeightKg, totalCapacityKg),
            ConfirmedOrDispatchedPlanCount = plans.Count,
            AvgLoadPlanVolumeUtilizationPct = plans.Count > 0
                ? Math.Round(plans.Average(p => p.VolumeUtilizationPct), 2)
                : null,
            LoadPlanPlacementSuccessRatePct = totalPlanItems > 0
                ? SafePct(totalPlacedItems, totalPlanItems)
                : null,
            NonCancelledRouteCount = nonCancelledRoutes.Count,
            CompletedRouteCount = completedRoutes,
            CancelledRouteCount = cancelledRoutes,
            RouteCompletionRatePct = SafePct(completedRoutes, nonCancelledRoutes.Count),
            CompletedStopCount = completedStops,
            SkippedStopCount = skippedStops,
            PendingStopCount = pendingStops,
            ArrivedStopCount = arrivedStops,
            StopCompletionRatePct = SafePct(completedStops, completedStops + skippedStops),
            OnTimeStopArrivalRatePct = timedStops.Count > 0
                ? SafePct(onTimeStops, timedStops.Count)
                : null,
            ImageParcelCount = imageParcels.Count,
            VerifiedImageParcelCount = verifiedImageParcels,
            VisionVerificationRatePct = SafePct(verifiedImageParcels, imageParcels.Count),
            AverageAiConfidencePct = scoredConfidence.Count > 0
                ? Math.Round(scoredConfidence.Average() * 100m, 2)
                : null,
            TotalAlertCount = alerts.Count,
            ActiveAlertCount = activeAlerts,
            ResolvedAlertCount = resolvedAlertsList.Count,
            DismissedAlertCount = dismissedAlerts,
            MeanTimeToResolveMinutes = mttrDurations.Count > 0
                ? Math.Round(mttrDurations.Average(), 2)
                : null
        };
    }

    public async Task<ParcelAnalyticsResponse> GetParcelAnalyticsAsync(
        DateTime? from,
        DateTime? to,
        CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = NormalizeAndValidateRange(from, to);

        var parcels = await QueryParcels(fromUtc, toUtc)
            .Select(p => new
            {
                p.Status,
                p.Weight,
                p.VolumeM3,
                Category = p.Category ?? "Uncategorized",
                p.Destination,
                p.CreatedAtUtc
            })
            .ToListAsync(ct);

        var total = parcels.Count;

        var dailyTrends = parcels
            .GroupBy(p => DateTime.SpecifyKind(p.CreatedAtUtc, DateTimeKind.Utc).Date)
            .OrderBy(g => g.Key)
            .Select(g => new DailyParcelTrendDto
            {
                Date = g.Key.ToString("yyyy-MM-dd"),
                IntakeCount = g.Count(),
                DeliveredStatusCount = g.Count(x => x.Status == ParcelStatus.Delivered),
                ExceptionStatusCount = g.Count(x => x.Status == ParcelStatus.Exception),
                TotalWeightKg = Math.Round(g.Sum(x => x.Weight), 2),
                TotalVolumeM3 = Math.Round(g.Sum(x => x.VolumeM3), 4)
            })
            .ToList();

        var statusBreakdown = parcels
            .GroupBy(p => p.Status.ToString())
            .OrderByDescending(g => g.Count())
            .Select(g => new BreakdownCountDto
            {
                Key = g.Key,
                Count = g.Count(),
                SharePct = SafePct(g.Count(), total)
            })
            .ToList();

        var categoryDistribution = parcels
            .GroupBy(p => string.IsNullOrWhiteSpace(p.Category) ? "Uncategorized" : p.Category.Trim())
            .OrderByDescending(g => g.Count())
            .Select(g => new CategoryDistributionDto
            {
                Category = g.Key,
                Count = g.Count(),
                TotalWeightKg = Math.Round(g.Sum(x => x.Weight), 2),
                TotalVolumeM3 = Math.Round(g.Sum(x => x.VolumeM3), 4)
            })
            .ToList();

        var destinationDistribution = parcels
            .GroupBy(p => string.IsNullOrWhiteSpace(p.Destination) ? "Unspecified" : p.Destination.Trim())
            .OrderByDescending(g => g.Count())
            .Take(15)
            .Select(g => new DestinationDistributionDto
            {
                Destination = g.Key,
                Count = g.Count(),
                DeliveredCount = g.Count(x => x.Status == ParcelStatus.Delivered),
                ExceptionCount = g.Count(x => x.Status == ParcelStatus.Exception)
            })
            .ToList();

        return new ParcelAnalyticsResponse
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            TotalParcels = total,
            DailyIntakeTrends = dailyTrends,
            StatusBreakdown = statusBreakdown,
            CategoryDistribution = categoryDistribution,
            DestinationDistribution = destinationDistribution
        };
    }

    public async Task<FleetUtilizationResponse> GetFleetUtilizationAsync(
        DateTime? from,
        DateTime? to,
        CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = NormalizeAndValidateRange(from, to);

        var trucks = await _db.Trucks.AsNoTracking().OrderBy(t => t.TruckCode).ToListAsync(ct);
        var activeParcels = await _db.Parcels
            .AsNoTracking()
            .Where(p => !string.IsNullOrWhiteSpace(p.TruckId) && p.Status != ParcelStatus.Delivered)
            .Select(p => new { TruckCode = p.TruckId!, p.Weight })
            .ToListAsync(ct);

        var activeByTruck = activeParcels
            .GroupBy(p => p.TruckCode.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var plans = await QueryConfirmedOrDispatchedPlans(fromUtc, toUtc).ToListAsync(ct);
        var plansByTruck = plans
            .GroupBy(p => p.TruckId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var routes = await QueryRoutes(fromUtc, toUtc)
            .Include(r => r.Truck)
            .Include(r => r.Stops)
            .ThenInclude(s => s.StopParcels)
            .AsSplitQuery()
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct);

        var truckReports = trucks.Select(t =>
        {
            activeByTruck.TryGetValue(t.TruckCode.Trim(), out var assigned);
            assigned ??= [];
            var assignedWeight = assigned.Sum(x => x.Weight);

            plansByTruck.TryGetValue(t.Id, out var truckPlans);
            truckPlans ??= [];

            return new TruckUtilizationReportDto
            {
                TruckId = t.Id,
                TruckCode = t.TruckCode,
                TruckType = t.TruckType,
                Status = t.Status.ToString(),
                MaxWeightCapacityKg = t.MaxWeightCapacity,
                ActiveAssignedWeightKg = Math.Round(assignedWeight, 2),
                RemainingWeightCapacityKg = Math.Round(Math.Max(0m, t.MaxWeightCapacity - assignedWeight), 2),
                WeightUtilizationPct = SafePct(assignedWeight, t.MaxWeightCapacity),
                ActiveParcelCount = assigned.Count,
                ConfirmedOrDispatchedPlanCount = truckPlans.Count,
                AvgPlanVolumeUtilizationPct = truckPlans.Count > 0
                    ? Math.Round(truckPlans.Average(p => p.VolumeUtilizationPct), 2)
                    : null,
                AvgPlanWeightUtilizationPct = truckPlans.Count > 0
                    ? Math.Round(truckPlans.Average(p => p.WeightUtilizationPct), 2)
                    : null
            };
        }).ToList();

        var totalCapacity = trucks.Sum(t => t.MaxWeightCapacity);
        var totalAssignedWeight = truckReports.Sum(t => t.ActiveAssignedWeightKg);
        var totalPlanItems = plans.Sum(p => p.ParcelCount + p.UnplacedCount);
        var totalPlacedItems = plans.Sum(p => p.ParcelCount);

        var nonCancelledRoutes = routes.Where(r => r.Status != RouteStatus.Cancelled).ToList();
        var completedRoutes = nonCancelledRoutes.Count(r => r.Status == RouteStatus.Completed);
        var cancelledRoutes = routes.Count(r => r.Status == RouteStatus.Cancelled);

        var allStops = nonCancelledRoutes.SelectMany(r => r.Stops ?? []).ToList();
        var completedStops = allStops.Count(s => s.Status == RouteStopStatus.Completed);
        var skippedStops = allStops.Count(s => s.Status == RouteStopStatus.Skipped);
        var timedStops = allStops.Where(s => s.EstimatedArrival.HasValue && s.ActualArrival.HasValue).ToList();
        var onTimeStops = timedStops.Count(s => s.ActualArrival!.Value <= s.EstimatedArrival!.Value);

        var routeReports = routes.Select(r =>
        {
            var stops = r.Stops ?? [];
            return new RoutePerformanceReportDto
            {
                RouteId = r.Id,
                RouteCode = r.RouteCode,
                RouteName = r.RouteName,
                TruckCode = r.Truck?.TruckCode ?? string.Empty,
                Status = r.Status.ToString(),
                TotalStops = stops.Count,
                CompletedStops = stops.Count(s => s.Status == RouteStopStatus.Completed),
                SkippedStops = stops.Count(s => s.Status == RouteStopStatus.Skipped),
                PendingStops = stops.Count(s => s.Status == RouteStopStatus.Pending),
                ArrivedStops = stops.Count(s => s.Status == RouteStopStatus.Arrived),
                AssignedParcelCount = stops.Sum(s => s.StopParcels?.Count ?? 0)
            };
        }).ToList();

        return new FleetUtilizationResponse
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            FleetWeightUtilizationPct = SafePct(totalAssignedWeight, totalCapacity),
            AvgLoadPlanVolumeUtilizationPct = plans.Count > 0
                ? Math.Round(plans.Average(p => p.VolumeUtilizationPct), 2)
                : null,
            LoadPlanPlacementSuccessRatePct = totalPlanItems > 0
                ? SafePct(totalPlacedItems, totalPlanItems)
                : null,
            NonCancelledRouteCount = nonCancelledRoutes.Count,
            CompletedRouteCount = completedRoutes,
            CancelledRouteCount = cancelledRoutes,
            RouteCompletionRatePct = SafePct(completedRoutes, nonCancelledRoutes.Count),
            StopCompletionRatePct = SafePct(completedStops, completedStops + skippedStops),
            StopsWithTimingDataCount = timedStops.Count,
            OnTimeStopArrivalRatePct = timedStops.Count > 0
                ? SafePct(onTimeStops, timedStops.Count)
                : null,
            Trucks = truckReports,
            Routes = routeReports
        };
    }

    public async Task<VisionAlertsAnalyticsResponse> GetVisionAlertsAnalyticsAsync(
        DateTime? from,
        DateTime? to,
        CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = NormalizeAndValidateRange(from, to);

        var parcels = await QueryParcels(fromUtc, toUtc)
            .Select(p => new { p.RegistrationMethod, p.MeasurementStatus, p.ConfidenceScore })
            .ToListAsync(ct);

        var alerts = await QueryAlerts(fromUtc, toUtc).ToListAsync(ct);

        var totalParcels = parcels.Count;
        var methodBreakdown = parcels
            .GroupBy(p => p.RegistrationMethod.ToString())
            .OrderByDescending(g => g.Count())
            .Select(g => new BreakdownCountDto
            {
                Key = g.Key,
                Count = g.Count(),
                SharePct = SafePct(g.Count(), totalParcels)
            })
            .ToList();

        var imageParcels = parcels.Where(p => p.RegistrationMethod == RegistrationMethod.IMAGE).ToList();
        var pendingImg = imageParcels.Count(p => p.MeasurementStatus == MeasurementStatus.PENDING);
        var estimatedImg = imageParcels.Count(p => p.MeasurementStatus == MeasurementStatus.ESTIMATED);
        var verifiedImg = imageParcels.Count(p => p.MeasurementStatus == MeasurementStatus.VERIFIED);

        var scored = imageParcels.Where(p => p.ConfidenceScore.HasValue).Select(p => p.ConfidenceScore!.Value).ToList();
        var highConf = scored.Count(c => c >= 0.80m);
        var medConf = scored.Count(c => c >= 0.50m && c < 0.80m);
        var lowConf = scored.Count(c => c < 0.50m);

        var totalAlerts = alerts.Count;
        var activeAlerts = alerts.Count(a => a.Status != AlertStatus.Resolved && a.Status != AlertStatus.Dismissed);
        var resolvedList = alerts.Where(a => a.Status == AlertStatus.Resolved).ToList();
        var dismissedAlerts = alerts.Count(a => a.Status == AlertStatus.Dismissed);
        var mttrList = resolvedList
            .Where(a => a.ResolvedAt.HasValue && a.ResolvedAt.Value >= a.CreatedAt)
            .Select(a => (a.ResolvedAt!.Value - a.CreatedAt).TotalMinutes)
            .ToList();

        return new VisionAlertsAnalyticsResponse
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            RegistrationMethodBreakdown = methodBreakdown,
            VerificationFunnel = new VisionVerificationFunnelDto
            {
                TotalImageParcels = imageParcels.Count,
                PendingCount = pendingImg,
                EstimatedCount = estimatedImg,
                VerifiedCount = verifiedImg,
                VerificationRatePct = SafePct(verifiedImg, imageParcels.Count)
            },
            ConfidenceDistribution = new ConfidenceDistributionDto
            {
                ScoredParcelCount = scored.Count,
                UnscoredImageParcelCount = imageParcels.Count - scored.Count,
                AverageConfidencePct = scored.Count > 0 ? Math.Round(scored.Average() * 100m, 2) : null,
                HighConfidenceCount = highConf,
                MediumConfidenceCount = medConf,
                LowConfidenceCount = lowConf
            },
            TotalAlerts = totalAlerts,
            ActiveAlerts = activeAlerts,
            ResolvedAlerts = resolvedList.Count,
            DismissedAlerts = dismissedAlerts,
            MeanTimeToResolveMinutes = mttrList.Count > 0 ? Math.Round(mttrList.Average(), 2) : null,
            AlertSeverityBreakdown = BuildBreakdown(alerts.Select(a => a.Severity.ToString()), totalAlerts),
            AlertCategoryBreakdown = BuildBreakdown(alerts.Select(a => a.Category.ToString()), totalAlerts),
            AlertStatusBreakdown = BuildBreakdown(alerts.Select(a => a.Status.ToString()), totalAlerts)
        };
    }

    private static readonly JsonSerializerOptions ExportJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public async Task<ReportExportResult> ExportAsync(
        string type,
        string format,
        DateTime? from,
        DateTime? to,
        CancellationToken ct = default)
    {
        var normalizedType = (type ?? string.Empty).Trim().ToLowerInvariant();
        var normalizedFormat = string.IsNullOrWhiteSpace(format)
            ? "csv"
            : format.Trim().ToLowerInvariant();

        if (normalizedFormat is not ("csv" or "json"))
            throw new ArgumentException("Export format must be 'csv' or 'json'.");

        var (fromUtc, toUtc) = NormalizeAndValidateRange(from, to);
        var generatedAtUtc = DateTime.UtcNow;
        var stamp = generatedAtUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

        switch (normalizedType)
        {
            case "parcels":
            {
                var rows = await QueryParcels(fromUtc, toUtc)
                    .OrderByDescending(p => p.CreatedAtUtc)
                    .Select(p => new ParcelExportRowDto
                    {
                        TrackingNumber = p.TrackingNumber,
                        Name = p.Name ?? p.TrackingNumber,
                        Category = p.Category ?? "Standard",
                        Destination = p.Destination,
                        LengthM = p.Length,
                        WidthM = p.Width,
                        HeightM = p.Height,
                        WeightKg = p.Weight,
                        VolumeM3 = p.VolumeM3,
                        DeliverySequence = p.DeliverySequence,
                        Fragile = p.Fragile,
                        Status = p.Status.ToString(),
                        TruckCode = p.TruckId ?? string.Empty,
                        RegistrationMethod = p.RegistrationMethod.ToString(),
                        MeasurementStatus = p.MeasurementStatus.ToString(),
                        ConfidenceScore = p.ConfidenceScore,
                        CreatedAtUtc = DateTime.SpecifyKind(p.CreatedAtUtc, DateTimeKind.Utc),
                        UpdatedAtUtc = DateTime.SpecifyKind(p.UpdatedAtUtc, DateTimeKind.Utc)
                    })
                    .ToListAsync(ct);

                return BuildExportResult(
                    "parcels",
                    normalizedFormat,
                    fromUtc,
                    toUtc,
                    generatedAtUtc,
                    stamp,
                    rows,
                    ["TrackingNumber", "Name", "Category", "Destination", "LengthM", "WidthM", "HeightM", "WeightKg", "VolumeM3", "DeliverySequence", "Fragile", "Status", "TruckCode", "RegistrationMethod", "MeasurementStatus", "ConfidenceScore", "CreatedAtUtc", "UpdatedAtUtc"],
                    r => [r.TrackingNumber, r.Name, r.Category, r.Destination, r.LengthM, r.WidthM, r.HeightM, r.WeightKg, r.VolumeM3, r.DeliverySequence, r.Fragile, r.Status, r.TruckCode, r.RegistrationMethod, r.MeasurementStatus, r.ConfidenceScore, r.CreatedAtUtc.ToString("O"), r.UpdatedAtUtc.ToString("O")]);
            }

            case "trucks":
            {
                var fleet = await GetFleetUtilizationAsync(fromUtc, toUtc, ct);
                var trucksByCode = await _db.Trucks.AsNoTracking().ToDictionaryAsync(t => t.Id, ct);
                var rows = fleet.Trucks.Select(t =>
                {
                    trucksByCode.TryGetValue(t.TruckId, out var entity);
                    return new TruckExportRowDto
                    {
                        TruckCode = t.TruckCode,
                        RegistrationNumber = entity?.RegistrationNumber ?? string.Empty,
                        TruckType = t.TruckType,
                        Status = t.Status,
                        LengthM = entity?.Length ?? 0m,
                        WidthM = entity?.Width ?? 0m,
                        HeightM = entity?.Height ?? 0m,
                        MaxWeightCapacityKg = t.MaxWeightCapacityKg,
                        ActiveAssignedWeightKg = t.ActiveAssignedWeightKg,
                        RemainingWeightCapacityKg = t.RemainingWeightCapacityKg,
                        WeightUtilizationPct = t.WeightUtilizationPct,
                        ActiveParcelCount = t.ActiveParcelCount
                    };
                }).ToList();

                return BuildExportResult(
                    "trucks",
                    normalizedFormat,
                    fromUtc,
                    toUtc,
                    generatedAtUtc,
                    stamp,
                    rows,
                    ["TruckCode", "RegistrationNumber", "TruckType", "Status", "LengthM", "WidthM", "HeightM", "MaxWeightCapacityKg", "ActiveAssignedWeightKg", "RemainingWeightCapacityKg", "WeightUtilizationPct", "ActiveParcelCount"],
                    r => [r.TruckCode, r.RegistrationNumber, r.TruckType, r.Status, r.LengthM, r.WidthM, r.HeightM, r.MaxWeightCapacityKg, r.ActiveAssignedWeightKg, r.RemainingWeightCapacityKg, r.WeightUtilizationPct, r.ActiveParcelCount]);
            }

            case "routes":
            {
                var routes = await QueryRoutes(fromUtc, toUtc)
                    .Include(r => r.Truck)
                    .Include(r => r.Stops)
                    .ThenInclude(s => s.StopParcels)
                    .AsSplitQuery()
                    .OrderByDescending(r => r.CreatedAt)
                    .ToListAsync(ct);

                var rows = routes.Select(r =>
                {
                    var stops = r.Stops ?? [];
                    return new RouteExportRowDto
                    {
                        RouteCode = r.RouteCode,
                        RouteName = r.RouteName,
                        TruckCode = r.Truck?.TruckCode ?? string.Empty,
                        Status = r.Status.ToString(),
                        TotalStops = stops.Count,
                        CompletedStops = stops.Count(s => s.Status == RouteStopStatus.Completed),
                        SkippedStops = stops.Count(s => s.Status == RouteStopStatus.Skipped),
                        PendingStops = stops.Count(s => s.Status == RouteStopStatus.Pending),
                        ArrivedStops = stops.Count(s => s.Status == RouteStopStatus.Arrived),
                        AssignedParcelCount = stops.Sum(s => s.StopParcels?.Count ?? 0),
                        CreatedAtUtc = r.CreatedAt.UtcDateTime,
                        UpdatedAtUtc = r.UpdatedAt.UtcDateTime
                    };
                }).ToList();

                return BuildExportResult(
                    "routes",
                    normalizedFormat,
                    fromUtc,
                    toUtc,
                    generatedAtUtc,
                    stamp,
                    rows,
                    ["RouteCode", "RouteName", "TruckCode", "Status", "TotalStops", "CompletedStops", "SkippedStops", "PendingStops", "ArrivedStops", "AssignedParcelCount", "CreatedAtUtc", "UpdatedAtUtc"],
                    r => [r.RouteCode, r.RouteName, r.TruckCode, r.Status, r.TotalStops, r.CompletedStops, r.SkippedStops, r.PendingStops, r.ArrivedStops, r.AssignedParcelCount, r.CreatedAtUtc.ToString("O"), r.UpdatedAtUtc.ToString("O")]);
            }

            case "loading-plans":
            {
                var q = _db.LoadingPlans
                    .AsNoTracking()
                    .Include(lp => lp.Truck)
                    .Include(lp => lp.Route)
                    .AsQueryable();
                if (fromUtc.HasValue) q = q.Where(lp => lp.CreatedAtUtc >= fromUtc.Value);
                if (toUtc.HasValue) q = q.Where(lp => lp.CreatedAtUtc <= toUtc.Value);

                var rows = await q
                    .OrderByDescending(lp => lp.CreatedAtUtc)
                    .Select(lp => new LoadingPlanExportRowDto
                    {
                        PlanCode = lp.PlanCode,
                        TruckCode = lp.Truck != null ? lp.Truck.TruckCode : string.Empty,
                        RouteCode = lp.Route != null ? lp.Route.RouteCode : string.Empty,
                        Status = lp.Status.ToString(),
                        ParcelCount = lp.ParcelCount,
                        UnplacedCount = lp.UnplacedCount,
                        TotalWeightKg = lp.TotalWeightKg,
                        MaxWeightCapacityKg = lp.MaxWeightCapacityKg,
                        UsedVolumeM3 = lp.UsedVolumeM3,
                        TruckVolumeM3 = lp.TruckVolumeM3,
                        VolumeUtilizationPct = lp.VolumeUtilizationPct,
                        WeightUtilizationPct = lp.WeightUtilizationPct,
                        CreatedAtUtc = DateTime.SpecifyKind(lp.CreatedAtUtc, DateTimeKind.Utc),
                        UpdatedAtUtc = DateTime.SpecifyKind(lp.UpdatedAtUtc, DateTimeKind.Utc)
                    })
                    .ToListAsync(ct);

                return BuildExportResult(
                    "loading-plans",
                    normalizedFormat,
                    fromUtc,
                    toUtc,
                    generatedAtUtc,
                    stamp,
                    rows,
                    ["PlanCode", "TruckCode", "RouteCode", "Status", "ParcelCount", "UnplacedCount", "TotalWeightKg", "MaxWeightCapacityKg", "UsedVolumeM3", "TruckVolumeM3", "VolumeUtilizationPct", "WeightUtilizationPct", "CreatedAtUtc", "UpdatedAtUtc"],
                    r => [r.PlanCode, r.TruckCode, r.RouteCode, r.Status, r.ParcelCount, r.UnplacedCount, r.TotalWeightKg, r.MaxWeightCapacityKg, r.UsedVolumeM3, r.TruckVolumeM3, r.VolumeUtilizationPct, r.WeightUtilizationPct, r.CreatedAtUtc.ToString("O"), r.UpdatedAtUtc.ToString("O")]);
            }

            case "alerts":
            {
                var rawAlerts = await QueryAlerts(fromUtc, toUtc)
                    .OrderByDescending(a => a.CreatedAt)
                    .Select(a => new
                    {
                        a.AlertCode,
                        a.Category,
                        a.AlertType,
                        a.Severity,
                        a.Status,
                        a.Title,
                        a.Message,
                        a.ParcelTrackingNumberSnapshot,
                        a.TruckCodeSnapshot,
                        a.RouteCodeSnapshot,
                        a.RouteStopNameSnapshot,
                        a.EscalationLevel,
                        a.CreatedAt,
                        a.AcknowledgedAt,
                        a.ResolvedAt
                    })
                    .ToListAsync(ct);

                var rows = rawAlerts.Select(a => new AlertExportRowDto
                {
                    AlertCode = a.AlertCode,
                    Category = a.Category.ToString(),
                    AlertType = a.AlertType.ToString(),
                    Severity = a.Severity.ToString(),
                    Status = a.Status.ToString(),
                    Title = a.Title,
                    Message = a.Message,
                    ParcelTrackingNumber = a.ParcelTrackingNumberSnapshot ?? string.Empty,
                    TruckCode = a.TruckCodeSnapshot ?? string.Empty,
                    RouteCode = a.RouteCodeSnapshot ?? string.Empty,
                    RouteStopName = a.RouteStopNameSnapshot ?? string.Empty,
                    EscalationLevel = a.EscalationLevel,
                    CreatedAtUtc = a.CreatedAt.UtcDateTime,
                    AcknowledgedAtUtc = a.AcknowledgedAt?.UtcDateTime,
                    ResolvedAtUtc = a.ResolvedAt?.UtcDateTime
                }).ToList();

                return BuildExportResult(
                    "alerts",
                    normalizedFormat,
                    fromUtc,
                    toUtc,
                    generatedAtUtc,
                    stamp,
                    rows,
                    ["AlertCode", "Category", "AlertType", "Severity", "Status", "Title", "Message", "ParcelTrackingNumber", "TruckCode", "RouteCode", "RouteStopName", "EscalationLevel", "CreatedAtUtc", "AcknowledgedAtUtc", "ResolvedAtUtc"],
                    r => [r.AlertCode, r.Category, r.AlertType, r.Severity, r.Status, r.Title, r.Message, r.ParcelTrackingNumber, r.TruckCode, r.RouteCode, r.RouteStopName, r.EscalationLevel, r.CreatedAtUtc.ToString("O"), r.AcknowledgedAtUtc?.ToString("O") ?? string.Empty, r.ResolvedAtUtc?.ToString("O") ?? string.Empty]);
            }

            default:
                throw new ArgumentException("Export type must be one of: parcels, trucks, routes, loading-plans, alerts.");
        }
    }

    private static ReportExportResult BuildExportResult<T>(
        string exportType,
        string format,
        DateTime? fromUtc,
        DateTime? toUtc,
        DateTime generatedAtUtc,
        string stamp,
        List<T> rows,
        string[] headers,
        Func<T, object?[]> rowSelector)
    {
        if (format == "json")
        {
            var envelope = new ReportExportEnvelopeDto<T>
            {
                ExportType = exportType,
                FromUtc = fromUtc,
                ToUtc = toUtc,
                GeneratedAtUtc = generatedAtUtc,
                RowCount = rows.Count,
                Records = rows
            };
            return new ReportExportResult
            {
                Content = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope, ExportJsonOptions)),
                ContentType = "application/json",
                FileName = $"cubetwin-{exportType}-{stamp}.json"
            };
        }

        var sb = new StringBuilder();
        sb.Append(string.Join(",", headers.Select(FormatCsvField))).Append("\r\n");
        foreach (var row in rows)
        {
            var values = rowSelector(row);
            sb.Append(string.Join(",", values.Select(FormatCsvValue))).Append("\r\n");
        }

        var utf8Bom = Encoding.UTF8.GetPreamble();
        var bodyBytes = Encoding.UTF8.GetBytes(sb.ToString());
        var combined = new byte[utf8Bom.Length + bodyBytes.Length];
        Buffer.BlockCopy(utf8Bom, 0, combined, 0, utf8Bom.Length);
        Buffer.BlockCopy(bodyBytes, 0, combined, utf8Bom.Length, bodyBytes.Length);

        return new ReportExportResult
        {
            Content = combined,
            ContentType = "text/csv",
            FileName = $"cubetwin-{exportType}-{stamp}.csv"
        };
    }

    private static string FormatCsvValue(object? value) =>
        value switch
        {
            null => string.Empty,
            string s => FormatCsvField(s),
            bool b => b ? "true" : "false",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => FormatCsvField(value.ToString() ?? string.Empty)
        };

    private static string FormatCsvField(string raw)
    {
        var sanitized = raw;
        if (sanitized.Length > 0 && sanitized[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            sanitized = "'" + sanitized;
        }

        if (sanitized.IndexOfAny([',', '"', '\r', '\n']) >= 0)
        {
            return $"\"{sanitized.Replace("\"", "\"\"")}\"";
        }

        return sanitized;
    }

    private IQueryable<Parcel> QueryParcels(DateTime? fromUtc, DateTime? toUtc)
    {
        var q = _db.Parcels.AsNoTracking();
        if (fromUtc.HasValue) q = q.Where(p => p.CreatedAtUtc >= fromUtc.Value);
        if (toUtc.HasValue) q = q.Where(p => p.CreatedAtUtc <= toUtc.Value);
        return q;
    }

    private IQueryable<LoadingPlan> QueryConfirmedOrDispatchedPlans(DateTime? fromUtc, DateTime? toUtc)
    {
        var q = _db.LoadingPlans
            .AsNoTracking()
            .Where(lp => lp.Status == LoadingPlanStatus.Confirmed || lp.Status == LoadingPlanStatus.Dispatched);
        if (fromUtc.HasValue) q = q.Where(lp => lp.CreatedAtUtc >= fromUtc.Value);
        if (toUtc.HasValue) q = q.Where(lp => lp.CreatedAtUtc <= toUtc.Value);
        return q;
    }

    private IQueryable<Models.Route> QueryRoutes(DateTime? fromUtc, DateTime? toUtc)
    {
        var q = _db.Routes.AsNoTracking();
        if (fromUtc.HasValue)
        {
            var fromOffset = new DateTimeOffset(fromUtc.Value, TimeSpan.Zero);
            q = q.Where(r => r.CreatedAt >= fromOffset);
        }
        if (toUtc.HasValue)
        {
            var toOffset = new DateTimeOffset(toUtc.Value, TimeSpan.Zero);
            q = q.Where(r => r.CreatedAt <= toOffset);
        }
        return q;
    }

    private IQueryable<Alert> QueryAlerts(DateTime? fromUtc, DateTime? toUtc)
    {
        var q = _db.Alerts.AsNoTracking();
        if (fromUtc.HasValue)
        {
            var fromOffset = new DateTimeOffset(fromUtc.Value, TimeSpan.Zero);
            q = q.Where(a => a.CreatedAt >= fromOffset);
        }
        if (toUtc.HasValue)
        {
            var toOffset = new DateTimeOffset(toUtc.Value, TimeSpan.Zero);
            q = q.Where(a => a.CreatedAt <= toOffset);
        }
        return q;
    }

    private static (DateTime? FromUtc, DateTime? ToUtc) NormalizeAndValidateRange(DateTime? from, DateTime? to)
    {
        DateTime? fromUtc = from.HasValue
            ? DateTime.SpecifyKind(from.Value.ToUniversalTime(), DateTimeKind.Utc)
            : null;
        DateTime? toUtc = to.HasValue
            ? DateTime.SpecifyKind(to.Value.ToUniversalTime(), DateTimeKind.Utc)
            : null;

        if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
            throw new ArgumentException("The 'from' date must be earlier than or equal to the 'to' date.");

        return (fromUtc, toUtc);
    }

    private static List<BreakdownCountDto> BuildBreakdown(IEnumerable<string> keys, int total) =>
        keys.GroupBy(k => k)
            .OrderByDescending(g => g.Count())
            .Select(g => new BreakdownCountDto
            {
                Key = g.Key,
                Count = g.Count(),
                SharePct = SafePct(g.Count(), total)
            })
            .ToList();

    private static decimal SafePct(decimal numerator, decimal denominator) =>
        denominator <= 0m ? 0m : Math.Round((numerator / denominator) * 100m, 2, MidpointRounding.AwayFromZero);
}
