using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CubeTwin.Api.Services;

public class LoadPlanNotFoundException(string message) : Exception(message);
public class LoadPlanValidationException(string message) : Exception(message);
public class LoadPlanConflictException(string message) : Exception(message);

public interface ILoadPlanService
{
    Task<LoadPlanResponse> GenerateAsync(GenerateLoadPlanRequest request, CancellationToken ct = default);
    Task<List<LoadPlanResponse>> GetAllAsync(CancellationToken ct = default);
    Task<LoadPlanResponse?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<LoadPlanResponse> ConfirmAsync(Guid id, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public class LoadPlanService : ILoadPlanService
{
    private readonly CubeTwinDbContext _db;
    private readonly ILoadPackingService _packing;
    private readonly IControlTowerNotificationService? _notifications;
    private readonly IAlertService? _alerts;

    public LoadPlanService(
        CubeTwinDbContext db,
        ILoadPackingService packing,
        IControlTowerNotificationService? notifications = null,
        IAlertService? alerts = null)
    {
        _db = db;
        _packing = packing;
        _notifications = notifications;
        _alerts = alerts;
    }

    public async Task<LoadPlanResponse> GenerateAsync(GenerateLoadPlanRequest request, CancellationToken ct = default)
    {
        if (!request.IncludeAllEligible && (request.ParcelIds is null || request.ParcelIds.Count == 0))
            throw new LoadPlanValidationException("Specify ParcelIds or set IncludeAllEligible to true.");

        var truck = await _db.Trucks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == request.TruckId, ct)
            ?? throw new LoadPlanNotFoundException($"No truck exists with id '{request.TruckId}'.");

        if (truck.Status == TruckStatus.Maintenance)
            throw new LoadPlanConflictException($"Truck '{truck.TruckCode}' is currently in Maintenance and cannot be used for load planning.");

        if (truck.Length <= 0 || truck.Width <= 0 || truck.Height <= 0 || truck.MaxWeightCapacity <= 0)
            throw new LoadPlanValidationException($"Truck '{truck.TruckCode}' has invalid dimensions or capacity.");

        CubeTwin.Api.Models.Route? targetRoute = null;
        Dictionary<Guid, (int SequenceNumber, string StopName)>? routeStopMap = null;
        if (request.RouteId.HasValue)
        {
            targetRoute = await _db.Routes
                .AsNoTracking()
                .Include(r => r.Stops)
                .ThenInclude(s => s.StopParcels)
                .FirstOrDefaultAsync(r => r.Id == request.RouteId.Value, ct)
                ?? throw new LoadPlanNotFoundException($"No route exists with id '{request.RouteId.Value}'.");

            if (targetRoute.TruckId != truck.Id)
                throw new LoadPlanConflictException($"Route '{targetRoute.RouteCode}' belongs to another truck and cannot be used with '{truck.TruckCode}'.");

            if (targetRoute.Status is not (RouteStatus.Planned or RouteStatus.InProgress))
                throw new LoadPlanConflictException($"Route '{targetRoute.RouteCode}' has status {targetRoute.Status} and cannot be used for load planning.");

            routeStopMap = new Dictionary<Guid, (int SequenceNumber, string StopName)>();
            foreach (var stop in targetRoute.Stops.Where(s => s.Status is RouteStopStatus.Pending or RouteStopStatus.Arrived))
            {
                foreach (var sp in stop.StopParcels)
                {
                    routeStopMap[sp.ParcelId] = (stop.SequenceNumber, stop.StopName);
                }
            }
        }

        var activePlacedParcelIds = await _db.LoadingPlanItems
            .AsNoTracking()
            .Where(i => i.IsPlaced && (i.LoadingPlan!.Status == LoadingPlanStatus.Confirmed || i.LoadingPlan.Status == LoadingPlanStatus.Dispatched))
            .Select(i => i.ParcelId)
            .Distinct()
            .ToListAsync(ct);

        List<Parcel> parcels;
        if (request.IncludeAllEligible)
        {
            var routeParcelIds = routeStopMap?.Keys.ToList();
            if (routeParcelIds is not null && routeParcelIds.Count == 0)
                throw new LoadPlanValidationException($"Route '{targetRoute!.RouteCode}' has no parcels assigned to active stops.");

            parcels = await _db.Parcels
                .AsNoTracking()
                .Where(p =>
                    (p.MeasurementStatus == MeasurementStatus.MANUAL || p.MeasurementStatus == MeasurementStatus.VERIFIED) &&
                    p.Status != ParcelStatus.Delivered &&
                    p.Length > 0 && p.Width > 0 && p.Height > 0 && p.Weight > 0 &&
                    (p.TruckId == null || p.TruckId == truck.TruckCode) &&
                    !activePlacedParcelIds.Contains(p.Id) &&
                    (routeParcelIds == null || routeParcelIds.Contains(p.Id)))
                .ToListAsync(ct);

            if (parcels.Count == 0)
                throw new LoadPlanValidationException("No eligible unassigned parcels are available for load planning.");
        }
        else
        {
            var distinctIds = request.ParcelIds!.Distinct().ToList();
            parcels = await _db.Parcels
                .AsNoTracking()
                .Where(p => distinctIds.Contains(p.Id))
                .ToListAsync(ct);

            if (parcels.Count != distinctIds.Count)
                throw new LoadPlanValidationException("One or more specified parcel IDs do not exist.");

            foreach (var p in parcels)
            {
                if (p.MeasurementStatus is not (MeasurementStatus.MANUAL or MeasurementStatus.VERIFIED))
                    throw new LoadPlanValidationException($"Parcel '{p.TrackingNumber}' is not verified (status: {p.MeasurementStatus}).");
                if (p.Status == ParcelStatus.Delivered)
                    throw new LoadPlanValidationException($"Parcel '{p.TrackingNumber}' is already Delivered and cannot be added to a loading plan.");
                if (p.Length <= 0 || p.Width <= 0 || p.Height <= 0 || p.Weight <= 0)
                    throw new LoadPlanValidationException($"Parcel '{p.TrackingNumber}' has invalid dimensions or weight.");
                if (activePlacedParcelIds.Contains(p.Id))
                    throw new LoadPlanConflictException($"Parcel '{p.TrackingNumber}' is already assigned to an active loading plan.");
                if (p.TruckId is not null && !string.Equals(p.TruckId, truck.TruckCode, StringComparison.OrdinalIgnoreCase))
                    throw new LoadPlanConflictException($"Parcel '{p.TrackingNumber}' is already assigned to truck '{p.TruckId}'.");
                if (routeStopMap is not null && !routeStopMap.ContainsKey(p.Id))
                    throw new LoadPlanConflictException($"Parcel '{p.TrackingNumber}' is not assigned to an active stop on route '{targetRoute!.RouteCode}'.");
            }
        }

        var selectedIds = parcels.Select(p => p.Id).ToHashSet();
        var existingOtherWeightKg = await _db.Parcels
            .AsNoTracking()
            .Where(p => p.TruckId == truck.TruckCode && p.Status != ParcelStatus.Delivered && !selectedIds.Contains(p.Id))
            .SumAsync(p => p.Weight, ct);

        var remainingTruckWeightKg = Math.Max(0m, truck.MaxWeightCapacity - existingOtherWeightKg);
        if (remainingTruckWeightKg <= 0m)
            throw new LoadPlanConflictException($"Truck '{truck.TruckCode}' has no remaining weight capacity.");

        var existingObstacles = await _db.LoadingPlanItems
            .AsNoTracking()
            .Where(i =>
                i.IsPlaced &&
                i.LoadingPlan!.TruckId == truck.Id &&
                (i.LoadingPlan.Status == LoadingPlanStatus.Confirmed || i.LoadingPlan.Status == LoadingPlanStatus.Dispatched) &&
                i.Parcel!.Status != ParcelStatus.Delivered &&
                !selectedIds.Contains(i.ParcelId))
            .Select(i => new OccupiedSpaceInput
            {
                PositionXMm = MeasurementUnitConverter.MetresToMm(i.PositionXM),
                PositionYMm = MeasurementUnitConverter.MetresToMm(i.PositionYM),
                PositionZMm = MeasurementUnitConverter.MetresToMm(i.PositionZM),
                OrientedLengthMm = MeasurementUnitConverter.MetresToMm(i.OrientedLengthM),
                OrientedWidthMm = MeasurementUnitConverter.MetresToMm(i.OrientedWidthM),
                OrientedHeightMm = MeasurementUnitConverter.MetresToMm(i.OrientedHeightM),
                Fragile = i.Parcel!.Fragile,
                RouteId = i.LoadingPlan!.RouteId,
                StopSequence = i.RouteStopSequence
            })
            .ToListAsync(ct);

        var truckInput = new PackingTruckInput
        {
            TruckId = truck.Id,
            TruckCode = truck.TruckCode,
            LengthMm = MeasurementUnitConverter.MetresToMm(truck.Length),
            WidthMm = MeasurementUnitConverter.MetresToMm(truck.Width),
            HeightMm = MeasurementUnitConverter.MetresToMm(truck.Height),
            MaxWeightCapacityKg = remainingTruckWeightKg,
            EnforceRouteLifo = request.RouteId.HasValue,
            TargetRouteId = request.RouteId,
            ExistingObstacles = existingObstacles
        };

        var parcelInputs = parcels.Select(p => new PackingParcelInput
        {
            ParcelId = p.Id,
            TrackingNumber = p.TrackingNumber,
            LengthMm = MeasurementUnitConverter.MetresToMm(p.Length),
            WidthMm = MeasurementUnitConverter.MetresToMm(p.Width),
            HeightMm = MeasurementUnitConverter.MetresToMm(p.Height),
            WeightKg = p.Weight,
            DeliverySequence = routeStopMap is not null && routeStopMap.TryGetValue(p.Id, out var stopInfo)
                ? stopInfo.SequenceNumber
                : p.DeliverySequence,
            Fragile = p.Fragile
        }).ToList();

        var packingResult = _packing.Pack(truckInput, parcelInputs);
        var parcelLookup = parcels.ToDictionary(p => p.Id);
        var now = DateTime.UtcNow;

        if (!request.SaveAsDraft)
        {
            return MapUnsavedPreview(truck, packingResult, parcelLookup, now, existingOtherWeightKg, targetRoute, routeStopMap);
        }

        var planCode = await GeneratePlanCodeAsync(ct);
        var plan = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = planCode,
            TruckId = truck.Id,
            RouteId = request.RouteId,
            Status = LoadingPlanStatus.Draft,
            ParcelCount = packingResult.PlacedParcels.Count,
            UnplacedCount = packingResult.UnplacedParcels.Count,
            TotalWeightKg = packingResult.TotalLoadedWeightKg,
            MaxWeightCapacityKg = truck.MaxWeightCapacity,
            UsedVolumeM3 = packingResult.UsedVolumeM3,
            TruckVolumeM3 = packingResult.TruckVolumeM3,
            VolumeUtilizationPct = packingResult.VolumeUtilizationPct,
            WeightUtilizationPct = truck.MaxWeightCapacity > 0
                ? Math.Round((packingResult.TotalLoadedWeightKg / truck.MaxWeightCapacity) * 100m, 2, MidpointRounding.AwayFromZero)
                : 0m,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Items = BuildPlanItems(packingResult, routeStopMap)
        };

        _db.LoadingPlans.Add(plan);
        await _db.SaveChangesAsync(ct);

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "LoadingPlanCreated",
                "LoadingPlan",
                plan.Id,
                $"Loading plan {plan.PlanCode} saved as Draft.",
                DateTime.UtcNow), ct);
        }

        return MapToResponse(plan, truck, parcelLookup, existingOtherWeightKg, targetRoute);
    }

    public async Task<List<LoadPlanResponse>> GetAllAsync(CancellationToken ct = default)
    {
        var plans = await _db.LoadingPlans
            .AsNoTracking()
            .Include(lp => lp.Truck)
            .Include(lp => lp.Route)
            .Include(lp => lp.Items)
            .ThenInclude(i => i.Parcel)
            .OrderByDescending(lp => lp.CreatedAtUtc)
            .ToListAsync(ct);

        var truckCodes = plans
            .Select(p => p.Truck?.TruckCode)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct()
            .ToList();

        var activeParcelsByTruck = truckCodes.Count == 0
            ? new Dictionary<string, List<(Guid Id, decimal Weight)>>()
            : (await _db.Parcels
                    .AsNoTracking()
                    .Where(p => p.TruckId != null && truckCodes.Contains(p.TruckId) && p.Status != ParcelStatus.Delivered)
                    .Select(p => new { p.TruckId, p.Id, p.Weight })
                    .ToListAsync(ct))
                .GroupBy(p => p.TruckId!)
                .ToDictionary(g => g.Key, g => g.Select(x => (x.Id, x.Weight)).ToList());

        return plans.Select(p =>
        {
            var otherWeight = ComputeOtherActiveWeightKg(p, activeParcelsByTruck);
            return MapToResponse(p, otherActiveWeightKg: otherWeight);
        }).ToList();
    }

    public async Task<LoadPlanResponse?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var plan = await _db.LoadingPlans
            .AsNoTracking()
            .Include(lp => lp.Truck)
            .Include(lp => lp.Route)
            .Include(lp => lp.Items)
            .ThenInclude(i => i.Parcel)
            .FirstOrDefaultAsync(lp => lp.Id == id, ct);

        if (plan is null)
            return null;

        var otherWeight = await GetOtherActiveWeightKgAsync(plan, ct);
        return MapToResponse(plan, otherActiveWeightKg: otherWeight);
    }

    public async Task<LoadPlanResponse> ConfirmAsync(Guid id, CancellationToken ct = default)
    {
        var planHeader = await _db.LoadingPlans
            .AsNoTracking()
            .Where(lp => lp.Id == id)
            .Select(lp => new { lp.Id, lp.TruckId })
            .FirstOrDefaultAsync(ct)
            ?? throw new LoadPlanNotFoundException($"No loading plan exists with id '{id}'.");

        await using var tx = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(ct)
            : null;

        try
        {
            if (_db.Database.IsRelational())
            {
                await _db.Database.ExecuteSqlRawAsync(
                    "SELECT 1 FROM trucks WHERE \"Id\" = {0} FOR UPDATE",
                    planHeader.TruckId);
                await _db.Database.ExecuteSqlRawAsync(
                    "SELECT 1 FROM loading_plans WHERE \"Id\" = {0} FOR UPDATE",
                    planHeader.Id);
            }

            var plan = await _db.LoadingPlans
                .Include(lp => lp.Truck)
                .Include(lp => lp.Route)
                .Include(lp => lp.Items)
                .ThenInclude(i => i.Parcel)
                .FirstOrDefaultAsync(lp => lp.Id == id, ct)
                ?? throw new LoadPlanNotFoundException($"No loading plan exists with id '{id}'.");

            if (plan.Status != LoadingPlanStatus.Draft)
                throw new LoadPlanConflictException($"Loading plan '{plan.PlanCode}' is already {plan.Status}.");

            var truck = plan.Truck
                ?? throw new LoadPlanConflictException("Assigned truck no longer exists.");

            if (truck.Status == TruckStatus.Maintenance)
                throw new LoadPlanConflictException($"Truck '{truck.TruckCode}' is under Maintenance.");

            var placedItems = plan.Items.Where(i => i.IsPlaced).ToList();
            if (placedItems.Count == 0)
                throw new LoadPlanConflictException("Cannot confirm a loading plan with zero placed parcels.");

            var placedParcelIds = placedItems.Select(i => i.ParcelId).Distinct().OrderBy(pid => pid).ToList();
            if (_db.Database.IsRelational())
            {
                foreach (var pid in placedParcelIds)
                {
                    await _db.Database.ExecuteSqlRawAsync(
                        "SELECT 1 FROM parcels WHERE \"Id\" = {0} FOR UPDATE",
                        pid);
                }
            }
            var conflictingPlanExists = await _db.LoadingPlanItems
                .AsNoTracking()
                .AnyAsync(i =>
                    i.LoadingPlanId != plan.Id &&
                    i.IsPlaced &&
                    placedParcelIds.Contains(i.ParcelId) &&
                    (i.LoadingPlan!.Status == LoadingPlanStatus.Confirmed || i.LoadingPlan.Status == LoadingPlanStatus.Dispatched),
                    ct);

            if (conflictingPlanExists)
                throw new LoadPlanConflictException("One or more placed parcels are already assigned to another active loading plan.");

            if (plan.RouteId.HasValue)
            {
                var route = plan.Route
                    ?? throw new LoadPlanConflictException("Associated route no longer exists.");

                if (route.TruckId != plan.TruckId)
                    throw new LoadPlanConflictException($"Route '{route.RouteCode}' no longer belongs to truck '{truck.TruckCode}'.");

                if (route.Status is not (RouteStatus.Planned or RouteStatus.InProgress))
                    throw new LoadPlanConflictException($"Route '{route.RouteCode}' is {route.Status} and cannot confirm loading plan '{plan.PlanCode}'.");

                var currentStopAssignments = await _db.RouteStopParcels
                    .AsNoTracking()
                    .Where(sp =>
                        sp.RouteStop.RouteId == route.Id &&
                        placedParcelIds.Contains(sp.ParcelId) &&
                        (sp.RouteStop.Status == RouteStopStatus.Pending || sp.RouteStop.Status == RouteStopStatus.Arrived))
                    .Select(sp => new { sp.ParcelId, sp.RouteStop.SequenceNumber })
                    .ToDictionaryAsync(x => x.ParcelId, x => x.SequenceNumber, ct);

                foreach (var item in placedItems)
                {
                    if (!currentStopAssignments.TryGetValue(item.ParcelId, out var currentSeq))
                        throw new LoadPlanConflictException($"Parcel '{item.Parcel?.TrackingNumber}' is no longer assigned to an active stop on route '{route.RouteCode}'. Regenerate the loading plan.");

                    if (item.RouteStopSequence.HasValue && item.RouteStopSequence.Value != currentSeq)
                        throw new LoadPlanConflictException($"Stop sequence for parcel '{item.Parcel?.TrackingNumber}' changed from #{item.RouteStopSequence.Value} to #{currentSeq}. Regenerate the loading plan.");
                }
            }

            decimal totalPlacedWeight = 0m;
            foreach (var item in placedItems)
            {
                var parcel = item.Parcel
                    ?? throw new LoadPlanConflictException($"Parcel '{item.ParcelId}' no longer exists.");

                if (parcel.Status == ParcelStatus.Delivered)
                    throw new LoadPlanConflictException($"Parcel '{parcel.TrackingNumber}' is already Delivered and cannot be loaded by plan '{plan.PlanCode}'.");

                if (parcel.MeasurementStatus is not (MeasurementStatus.MANUAL or MeasurementStatus.VERIFIED))
                    throw new LoadPlanConflictException($"Parcel '{parcel.TrackingNumber}' is no longer verified.");

                if (parcel.TruckId is not null && !string.Equals(parcel.TruckId, truck.TruckCode, StringComparison.OrdinalIgnoreCase))
                    throw new LoadPlanConflictException($"Parcel '{parcel.TrackingNumber}' is already assigned to truck '{parcel.TruckId}'.");

                totalPlacedWeight += parcel.Weight;
            }

            var otherAssignedWeight = await _db.Parcels
                .AsNoTracking()
                .Where(p => p.TruckId == truck.TruckCode && p.Status != ParcelStatus.Delivered && !placedParcelIds.Contains(p.Id))
                .SumAsync(p => p.Weight, ct);

            if (otherAssignedWeight + totalPlacedWeight > truck.MaxWeightCapacity)
                throw new LoadPlanConflictException($"Confirming plan '{plan.PlanCode}' would exceed truck '{truck.TruckCode}' weight capacity.");

            var now = DateTime.UtcNow;
            plan.Status = LoadingPlanStatus.Confirmed;
            plan.UpdatedAtUtc = now;

            // Only assign placed parcels; unplaced items remain unassigned.
            foreach (var item in placedItems)
            {
                var parcel = item.Parcel!;
                parcel.TruckId = truck.TruckCode;
                parcel.Status = ParcelStatus.Loading;
                parcel.UpdatedAtUtc = now;
            }

            await _db.SaveChangesAsync(ct);
            if (_alerts is not null)
            {
                foreach (var item in placedItems)
                {
                    var parcel = item.Parcel!;
                    await _alerts.ResolveActiveAlertByDedupeKeyAsync(
                        $"IncompleteParcelInformation:{parcel.Id:D}",
                        $"Parcel '{parcel.TrackingNumber}' was assigned to truck '{truck.TruckCode}' via loading plan '{plan.PlanCode}'.",
                        ct);
                }

                await _alerts.SyncTruckCapacityAlertAsync(truck.TruckCode, ct);
            }
            if (tx is not null)
                await tx.CommitAsync(ct);

            if (_notifications is not null)
            {
                await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                    "LoadingPlanConfirmed",
                    "LoadingPlan",
                    plan.Id,
                    $"Loading plan {plan.PlanCode} confirmed for truck {truck.TruckCode}.",
                    DateTime.UtcNow), ct);
            }

            return MapToResponse(plan, otherActiveWeightKg: otherAssignedWeight);
        }
        catch
        {
            if (tx is not null)
                await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var plan = await _db.LoadingPlans.FirstOrDefaultAsync(lp => lp.Id == id, ct)
            ?? throw new LoadPlanNotFoundException($"No loading plan exists with id '{id}'.");

        if (plan.Status != LoadingPlanStatus.Draft)
            throw new LoadPlanConflictException($"Loading plan '{plan.PlanCode}' cannot be deleted because its status is {plan.Status}.");

        _db.LoadingPlans.Remove(plan);
        await _db.SaveChangesAsync(ct);

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "LoadingPlanDeleted",
                "LoadingPlan",
                plan.Id,
                $"Draft loading plan {plan.PlanCode} deleted.",
                DateTime.UtcNow), ct);
        }
    }

    private async Task<string> GeneratePlanCodeAsync(CancellationToken ct)
    {
        var prefix = $"LP-{DateTime.UtcNow:yyyyMMdd}";
        for (var i = 0; i < 10; i++)
        {
            var code = $"{prefix}-{Random.Shared.Next(1000, 9999)}";
            if (!await _db.LoadingPlans.AnyAsync(lp => lp.PlanCode == code, ct))
                return code;
        }
        return $"LP-{Guid.NewGuid():N}"[..18].ToUpperInvariant();
    }

    private static List<LoadingPlanItem> BuildPlanItems(
        LoadPackingResult result,
        Dictionary<Guid, (int SequenceNumber, string StopName)>? routeStopMap = null)
    {
        var items = new List<LoadingPlanItem>();
        foreach (var p in result.PlacedParcels)
        {
            (int SequenceNumber, string StopName) stopInfo = default;
            var hasStop = routeStopMap is not null && routeStopMap.TryGetValue(p.ParcelId, out stopInfo);
            items.Add(new LoadingPlanItem
            {
                Id = Guid.NewGuid(),
                ParcelId = p.ParcelId,
                LoadingSequence = p.LoadingSequence,
                RouteStopSequence = hasStop ? stopInfo.SequenceNumber : null,
                RouteStopName = hasStop ? stopInfo.StopName : null,
                IsPlaced = true,
                UnplacedReason = null,
                PositionXM = MeasurementUnitConverter.MmToMetres(p.PositionXMm),
                PositionYM = MeasurementUnitConverter.MmToMetres(p.PositionYMm),
                PositionZM = MeasurementUnitConverter.MmToMetres(p.PositionZMm),
                OrientedLengthM = MeasurementUnitConverter.MmToMetres(p.OrientedLengthMm),
                OrientedWidthM = MeasurementUnitConverter.MmToMetres(p.OrientedWidthMm),
                OrientedHeightM = MeasurementUnitConverter.MmToMetres(p.OrientedHeightMm),
                RotationYawDeg = p.RotationYawDeg
            });
        }

        foreach (var u in result.UnplacedParcels)
        {
            (int SequenceNumber, string StopName) stopInfo = default;
            var hasStop = routeStopMap is not null && routeStopMap.TryGetValue(u.ParcelId, out stopInfo);
            items.Add(new LoadingPlanItem
            {
                Id = Guid.NewGuid(),
                ParcelId = u.ParcelId,
                LoadingSequence = 0,
                RouteStopSequence = hasStop ? stopInfo.SequenceNumber : null,
                RouteStopName = hasStop ? stopInfo.StopName : null,
                IsPlaced = false,
                UnplacedReason = u.Reason.ToString(),
                PositionXM = 0m,
                PositionYM = 0m,
                PositionZM = 0m,
                OrientedLengthM = MeasurementUnitConverter.MmToMetres(u.LengthMm),
                OrientedWidthM = MeasurementUnitConverter.MmToMetres(u.WidthMm),
                OrientedHeightM = MeasurementUnitConverter.MmToMetres(u.HeightMm),
                RotationYawDeg = 0
            });
        }

        return items;
    }

    private static LoadPlanResponse MapUnsavedPreview(
        Truck truck,
        LoadPackingResult result,
        Dictionary<Guid, Parcel> parcels,
        DateTime now,
        decimal otherActiveWeightKg = 0m,
        CubeTwin.Api.Models.Route? route = null,
        Dictionary<Guid, (int SequenceNumber, string StopName)>? routeStopMap = null) => new()
    {
        Id = null,
        PlanCode = "PREVIEW",
        IsSaved = false,
        TruckId = truck.Id,
        TruckCode = truck.TruckCode,
        RouteId = route?.Id,
        RouteCode = route?.RouteCode,
        RouteName = route?.RouteName,
        RegistrationNumber = truck.RegistrationNumber,
        TruckLengthM = truck.Length,
        TruckWidthM = truck.Width,
        TruckHeightM = truck.Height,
        Status = LoadingPlanStatus.Draft,
        ParcelCount = result.PlacedParcels.Count,
        UnplacedCount = result.UnplacedParcels.Count,
        TotalWeightKg = result.TotalLoadedWeightKg,
        MaxWeightCapacityKg = truck.MaxWeightCapacity,
        RemainingWeightCapacityKg = Math.Max(0m, truck.MaxWeightCapacity - otherActiveWeightKg - result.TotalLoadedWeightKg),
        UsedVolumeM3 = result.UsedVolumeM3,
        TruckVolumeM3 = result.TruckVolumeM3,
        RemainingVolumeM3 = result.RemainingVolumeM3,
        VolumeUtilizationPct = result.VolumeUtilizationPct,
        WeightUtilizationPct = truck.MaxWeightCapacity > 0
            ? Math.Round((result.TotalLoadedWeightKg / truck.MaxWeightCapacity) * 100m, 2, MidpointRounding.AwayFromZero)
            : 0m,
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
        PlacedParcels = result.PlacedParcels.Select(p => new LoadPlanItemResponse
        {
            Id = Guid.Empty,
            ParcelId = p.ParcelId,
            TrackingNumber = p.TrackingNumber,
            Destination = parcels[p.ParcelId].Destination,
            DeliverySequence = p.DeliverySequence,
            RouteStopSequence = routeStopMap is not null && routeStopMap.TryGetValue(p.ParcelId, out var stopInfo)
                ? stopInfo.SequenceNumber
                : null,
            RouteStopName = routeStopMap is not null && routeStopMap.TryGetValue(p.ParcelId, out var stopNameInfo)
                ? stopNameInfo.StopName
                : null,
            Fragile = p.Fragile,
            LoadingSequence = p.LoadingSequence,
            IsPlaced = true,
            PositionXM = MeasurementUnitConverter.MmToMetres(p.PositionXMm),
            PositionYM = MeasurementUnitConverter.MmToMetres(p.PositionYMm),
            PositionZM = MeasurementUnitConverter.MmToMetres(p.PositionZMm),
            OrientedLengthM = MeasurementUnitConverter.MmToMetres(p.OrientedLengthMm),
            OrientedWidthM = MeasurementUnitConverter.MmToMetres(p.OrientedWidthMm),
            OrientedHeightM = MeasurementUnitConverter.MmToMetres(p.OrientedHeightMm),
            RotationYawDeg = p.RotationYawDeg,
            WeightKg = p.WeightKg,
            VolumeM3 = p.VolumeM3
        }).ToList(),
        UnplacedParcels = result.UnplacedParcels.Select(u => new LoadPlanItemResponse
        {
            Id = Guid.Empty,
            ParcelId = u.ParcelId,
            TrackingNumber = u.TrackingNumber,
            Destination = parcels[u.ParcelId].Destination,
            DeliverySequence = u.DeliverySequence,
            RouteStopSequence = routeStopMap is not null && routeStopMap.TryGetValue(u.ParcelId, out var stopInfo)
                ? stopInfo.SequenceNumber
                : null,
            RouteStopName = routeStopMap is not null && routeStopMap.TryGetValue(u.ParcelId, out var stopNameInfo)
                ? stopNameInfo.StopName
                : null,
            Fragile = u.Fragile,
            LoadingSequence = 0,
            IsPlaced = false,
            UnplacedReason = u.Reason.ToString(),
            OrientedLengthM = MeasurementUnitConverter.MmToMetres(u.LengthMm),
            OrientedWidthM = MeasurementUnitConverter.MmToMetres(u.WidthMm),
            OrientedHeightM = MeasurementUnitConverter.MmToMetres(u.HeightMm),
            WeightKg = u.WeightKg,
            VolumeM3 = Math.Round((u.LengthMm * u.WidthMm * u.HeightMm) / 1_000_000_000m, 6, MidpointRounding.AwayFromZero)
        }).ToList()
    };

    private async Task<decimal> GetOtherActiveWeightKgAsync(LoadingPlan plan, CancellationToken ct)
    {
        var truckCode = plan.Truck?.TruckCode;
        if (string.IsNullOrWhiteSpace(truckCode))
            return 0m;

        var placedIds = plan.Items.Where(i => i.IsPlaced).Select(i => i.ParcelId).ToHashSet();
        return await _db.Parcels
            .AsNoTracking()
            .Where(p => p.TruckId == truckCode && p.Status != ParcelStatus.Delivered && !placedIds.Contains(p.Id))
            .SumAsync(p => p.Weight, ct);
    }

    private static decimal ComputeOtherActiveWeightKg(
        LoadingPlan plan,
        Dictionary<string, List<(Guid Id, decimal Weight)>> activeParcelsByTruck)
    {
        var truckCode = plan.Truck?.TruckCode;
        if (string.IsNullOrWhiteSpace(truckCode) || !activeParcelsByTruck.TryGetValue(truckCode, out var parcels))
            return 0m;

        var placedIds = plan.Items.Where(i => i.IsPlaced).Select(i => i.ParcelId).ToHashSet();
        return parcels.Where(p => !placedIds.Contains(p.Id)).Sum(p => p.Weight);
    }

    private static LoadPlanResponse MapToResponse(
        LoadingPlan plan,
        Truck? truckOverride = null,
        Dictionary<Guid, Parcel>? parcelOverrides = null,
        decimal otherActiveWeightKg = 0m,
        CubeTwin.Api.Models.Route? routeOverride = null)
    {
        var truck = truckOverride ?? plan.Truck;
        var route = routeOverride ?? plan.Route;
        var activePlanWeightKg = plan.Status is LoadingPlanStatus.Confirmed or LoadingPlanStatus.Dispatched
            ? plan.Items
                .Where(i => i.IsPlaced)
                .Sum(i =>
                {
                    var p = i.Parcel ?? (parcelOverrides is not null && parcelOverrides.TryGetValue(i.ParcelId, out var ov) ? ov : null);
                    return p is not null && p.Status != ParcelStatus.Delivered ? p.Weight : 0m;
                })
            : plan.TotalWeightKg;
        var remainingWeightKg = Math.Max(0m, plan.MaxWeightCapacityKg - otherActiveWeightKg - activePlanWeightKg);
        var items = plan.Items.Select(i =>
        {
            var parcel = i.Parcel ?? (parcelOverrides is not null && parcelOverrides.TryGetValue(i.ParcelId, out var p) ? p : null);
            var vol = Math.Round(i.OrientedLengthM * i.OrientedWidthM * i.OrientedHeightM, 6, MidpointRounding.AwayFromZero);
            return new LoadPlanItemResponse
            {
                Id = i.Id,
                ParcelId = i.ParcelId,
                TrackingNumber = parcel?.TrackingNumber ?? string.Empty,
                Destination = parcel?.Destination ?? string.Empty,
                DeliverySequence = i.RouteStopSequence ?? parcel?.DeliverySequence ?? 0,
                RouteStopSequence = i.RouteStopSequence,
                RouteStopName = i.RouteStopName,
                Fragile = parcel?.Fragile ?? false,
                LoadingSequence = i.LoadingSequence,
                IsPlaced = i.IsPlaced,
                UnplacedReason = i.UnplacedReason,
                PositionXM = i.PositionXM,
                PositionYM = i.PositionYM,
                PositionZM = i.PositionZM,
                OrientedLengthM = i.OrientedLengthM,
                OrientedWidthM = i.OrientedWidthM,
                OrientedHeightM = i.OrientedHeightM,
                RotationYawDeg = i.RotationYawDeg,
                WeightKg = parcel?.Weight ?? 0m,
                VolumeM3 = vol
            };
        }).ToList();

        return new LoadPlanResponse
        {
            Id = plan.Id,
            PlanCode = plan.PlanCode,
            IsSaved = true,
            TruckId = plan.TruckId,
            TruckCode = truck?.TruckCode ?? string.Empty,
            RouteId = plan.RouteId,
            RouteCode = route?.RouteCode,
            RouteName = route?.RouteName,
            RegistrationNumber = truck?.RegistrationNumber ?? string.Empty,
            TruckLengthM = truck?.Length ?? 0m,
            TruckWidthM = truck?.Width ?? 0m,
            TruckHeightM = truck?.Height ?? 0m,
            Status = plan.Status,
            ParcelCount = plan.ParcelCount,
            UnplacedCount = plan.UnplacedCount,
            TotalWeightKg = plan.TotalWeightKg,
            MaxWeightCapacityKg = plan.MaxWeightCapacityKg,
            RemainingWeightCapacityKg = remainingWeightKg,
            UsedVolumeM3 = plan.UsedVolumeM3,
            TruckVolumeM3 = plan.TruckVolumeM3,
            RemainingVolumeM3 = Math.Max(0m, plan.TruckVolumeM3 - plan.UsedVolumeM3),
            VolumeUtilizationPct = plan.VolumeUtilizationPct,
            WeightUtilizationPct = plan.WeightUtilizationPct,
            CreatedAtUtc = plan.CreatedAtUtc,
            UpdatedAtUtc = plan.UpdatedAtUtc,
            PlacedParcels = items.Where(i => i.IsPlaced).OrderBy(i => i.LoadingSequence).ToList(),
            UnplacedParcels = items.Where(i => !i.IsPlaced).ToList()
        };
    }
}
