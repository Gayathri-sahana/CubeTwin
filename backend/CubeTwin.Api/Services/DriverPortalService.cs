using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace CubeTwin.Api.Services;

/// <summary>
/// Server-side isolated self-service backend for authenticated Driver accounts.
/// All queries and mutations are scoped strictly to the authenticated user's linked active fleet
/// Driver and that driver's currently active truck assignment.
/// </summary>
public sealed class DriverPortalService : IDriverPortalService
{
    private readonly CubeTwinDbContext _db;
    private readonly LoginAccountRules _rules;
    private readonly IAlertService _alerts;
    private readonly IControlTowerNotificationService? _notifications;

    public DriverPortalService(
        CubeTwinDbContext db,
        LoginAccountRules rules,
        IAlertService alerts,
        IControlTowerNotificationService? notifications = null)
    {
        _db = db;
        _rules = rules;
        _alerts = alerts;
        _notifications = notifications;
    }

    public async Task<AuthServiceResult<DriverPortalDashboardResponse>> GetDashboardAsync(
        Guid userId,
        Guid claimDriverId,
        CancellationToken ct = default)
    {
        var (ctx, error) = await ResolveAuthenticatedDriverAsync(userId, claimDriverId, ct);
        if (error is not null)
            return AuthServiceResult<DriverPortalDashboardResponse>.Fail(error.StatusCode, error.ErrorTitle!, error.ErrorDetail!);

        var historyRows = await _db.DriverAssignments
            .AsNoTracking()
            .Where(a => a.DriverId == ctx!.Driver.Id)
            .Include(a => a.Truck)
            .OrderByDescending(a => a.IsActive)
            .ThenByDescending(a => a.AssignedAtUtc)
            .ToListAsync(ct);

        var activeAssignment = historyRows.FirstOrDefault(a => a.IsActive);

        DriverAssignedTruckInfo? assignedTruck = activeAssignment is null
            ? null
            : new DriverAssignedTruckInfo(
                activeAssignment.Id,
                activeAssignment.TruckId,
                activeAssignment.Truck?.TruckCode ?? "UNKNOWN",
                activeAssignment.Truck?.RegistrationNumber ?? "UNKNOWN",
                activeAssignment.Truck?.TruckType ?? string.Empty,
                activeAssignment.AssignedAtUtc);

        List<RouteSummaryResponse> routes = [];
        if (activeAssignment is not null)
        {
            routes = await _db.Routes
                .AsNoTracking()
                .Where(r => r.TruckId == activeAssignment.TruckId)
                .OrderByDescending(r => r.CreatedAt)
                .ThenBy(r => r.RouteCode)
                .Select(r => new RouteSummaryResponse
                {
                    Id = r.Id,
                    RouteCode = r.RouteCode,
                    RouteName = r.RouteName,
                    TruckId = r.TruckId,
                    Truck = new RouteTruckResponse
                    {
                        Id = r.Truck.Id,
                        TruckCode = r.Truck.TruckCode,
                        RegistrationNumber = r.Truck.RegistrationNumber,
                        TruckType = r.Truck.TruckType,
                        MaxWeightCapacity = r.Truck.MaxWeightCapacity,
                        Status = r.Truck.Status
                    },
                    Status = r.Status,
                    CreatedAt = r.CreatedAt,
                    UpdatedAt = r.UpdatedAt,
                    StopCount = r.Stops.Count,
                    ParcelCount = r.Stops.SelectMany(s => s.StopParcels).Count(),
                    AssignedWeight = r.Stops
                        .SelectMany(s => s.StopParcels)
                        .Where(sp => sp.Parcel.Status != ParcelStatus.Delivered)
                        .Sum(sp => sp.Parcel.Weight)
                })
                .ToListAsync(ct);
        }

        var history = historyRows.Select(a => new DriverAssignmentHistoryResponse(
            a.Id,
            ctx!.Driver.Id,
            ctx.Driver.DriverCode,
            ctx.Driver.FullName,
            a.TruckId,
            a.Truck?.TruckCode ?? "UNKNOWN",
            a.Truck?.RegistrationNumber ?? "UNKNOWN",
            a.AssignedAtUtc,
            a.ReleasedAtUtc,
            a.IsActive)).ToList();

        var profile = new DriverPortalProfileResponse(
            ctx!.Driver.Id,
            ctx.Driver.DriverCode,
            ctx.Driver.FullName,
            ctx.Driver.PhoneNumber,
            ctx.Driver.LicenceExpiryDate,
            DriverService.ComputeLicenceStatus(ctx.Driver.LicenceExpiryDate),
            ctx.Driver.IsActive);

        return AuthServiceResult<DriverPortalDashboardResponse>.Ok(
            new DriverPortalDashboardResponse(profile, assignedTruck, routes, history));
    }

    public async Task<AuthServiceResult<RouteDetailResponse>> GetRouteDetailAsync(
        Guid userId,
        Guid claimDriverId,
        Guid routeId,
        CancellationToken ct = default)
    {
        var (ctx, error) = await ResolveAuthenticatedDriverAsync(userId, claimDriverId, ct);
        if (error is not null)
            return AuthServiceResult<RouteDetailResponse>.Fail(error.StatusCode, error.ErrorTitle!, error.ErrorDetail!);

        if (ctx!.ActiveTruckId is null)
            return NotFoundRoute<RouteDetailResponse>(routeId);

        var truckId = ctx.ActiveTruckId.Value;

        var route = await _db.Routes
            .AsNoTracking()
            .Where(r => r.Id == routeId && r.TruckId == truckId)
            .Select(r => new RouteDetailResponse
            {
                Id = r.Id,
                RouteCode = r.RouteCode,
                RouteName = r.RouteName,
                TruckId = r.TruckId,
                Truck = new RouteTruckResponse
                {
                    Id = r.Truck.Id,
                    TruckCode = r.Truck.TruckCode,
                    RegistrationNumber = r.Truck.RegistrationNumber,
                    TruckType = r.Truck.TruckType,
                    MaxWeightCapacity = r.Truck.MaxWeightCapacity,
                    Status = r.Truck.Status
                },
                Status = r.Status,
                CreatedAt = r.CreatedAt,
                UpdatedAt = r.UpdatedAt,
                StopCount = r.Stops.Count,
                ParcelCount = r.Stops.SelectMany(s => s.StopParcels).Count(),
                AssignedWeight = r.Stops
                    .SelectMany(s => s.StopParcels)
                    .Where(sp => sp.Parcel.Status != ParcelStatus.Delivered)
                    .Sum(sp => sp.Parcel.Weight),
                Stops = r.Stops
                    .OrderBy(s => s.SequenceNumber)
                    .Select(s => new RouteStopResponse
                    {
                        Id = s.Id,
                        RouteId = s.RouteId,
                        StopName = s.StopName,
                        Destination = s.Destination,
                        Address = s.Address,
                        SequenceNumber = s.SequenceNumber,
                        Status = s.Status,
                        EstimatedArrival = s.EstimatedArrival,
                        ActualArrival = s.ActualArrival,
                        ParcelCount = s.StopParcels.Count,
                        AssignedWeight = s.StopParcels
                            .Where(sp => sp.Parcel.Status != ParcelStatus.Delivered)
                            .Sum(sp => sp.Parcel.Weight),
                        Parcels = s.StopParcels
                            .OrderBy(sp => sp.Parcel.DeliverySequence)
                            .ThenBy(sp => sp.Parcel.TrackingNumber)
                            .Select(sp => new RouteStopParcelResponse
                            {
                                ParcelId = sp.ParcelId,
                                TrackingNumber = sp.Parcel.TrackingNumber,
                                Destination = sp.Parcel.Destination,
                                Weight = sp.Parcel.Weight,
                                DeliverySequence = sp.Parcel.DeliverySequence,
                                Fragile = sp.Parcel.Fragile,
                                Status = sp.Parcel.Status,
                                AssignedAt = sp.AssignedAt
                            })
                            .ToList()
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (route is null)
            return NotFoundRoute<RouteDetailResponse>(routeId);

        return AuthServiceResult<RouteDetailResponse>.Ok(route);
    }

    public async Task<AuthServiceResult<RouteStopResponse>> UpdateStopStatusAsync(
        Guid userId,
        Guid claimDriverId,
        Guid routeId,
        Guid stopId,
        DriverStopStatusUpdateRequest request,
        CancellationToken ct = default)
    {
        if (!Enum.IsDefined(request.Status) ||
            request.Status is not (RouteStopStatus.Arrived or RouteStopStatus.Completed or RouteStopStatus.Skipped))
        {
            return AuthServiceResult<RouteStopResponse>.Fail(
                StatusCodes.Status400BadRequest,
                "Invalid stop status",
                "Drivers may only update a stop status to Arrived, Completed, or Skipped.");
        }

        var (ctx, error) = await ResolveAuthenticatedDriverAsync(userId, claimDriverId, ct);
        if (error is not null)
            return AuthServiceResult<RouteStopResponse>.Fail(error.StatusCode, error.ErrorTitle!, error.ErrorDetail!);

        if (ctx!.ActiveTruckId is null)
            return NotFoundRoute<RouteStopResponse>(routeId);

        var truckId = ctx.ActiveTruckId.Value;

        var route = await _db.Routes
            .Include(r => r.Truck)
            .Include(r => r.Stops)
                .ThenInclude(s => s.StopParcels)
                    .ThenInclude(sp => sp.Parcel)
            .FirstOrDefaultAsync(r => r.Id == routeId && r.TruckId == truckId, ct);

        if (route is null)
            return NotFoundRoute<RouteStopResponse>(routeId);

        if (route.Status is not (RouteStatus.Planned or RouteStatus.InProgress))
        {
            return AuthServiceResult<RouteStopResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Route is closed",
                $"Cannot update stops on route '{route.RouteCode}' because its status is {route.Status}.");
        }

        var stop = route.Stops.FirstOrDefault(s => s.Id == stopId);
        if (stop is null)
        {
            return AuthServiceResult<RouteStopResponse>.Fail(
                StatusCodes.Status404NotFound,
                "Stop not found",
                $"Stop '{stopId}' was not found on your assigned route.");
        }

        if (stop.Status is RouteStopStatus.Completed or RouteStopStatus.Skipped)
        {
            return AuthServiceResult<RouteStopResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Stop is closed",
                $"Stop '{stop.StopName}' is already {stop.Status} and cannot be modified.");
        }

        if (request.Status == RouteStopStatus.Completed)
        {
            var blockingStop = route.Stops
                .Where(s => s.SequenceNumber < stop.SequenceNumber &&
                            s.Status is RouteStopStatus.Pending or RouteStopStatus.Arrived)
                .OrderBy(s => s.SequenceNumber)
                .FirstOrDefault();

            if (blockingStop is not null)
            {
                return AuthServiceResult<RouteStopResponse>.Fail(
                    StatusCodes.Status409Conflict,
                    "Out-of-order stop completion",
                    $"Stop #{stop.SequenceNumber} ({stop.StopName}) cannot be completed while preceding stop " +
                    $"#{blockingStop.SequenceNumber} ({blockingStop.StopName}) is still {blockingStop.Status}. " +
                    "Complete or explicitly skip preceding stops first.");
            }
        }

        if (request.Status == RouteStopStatus.Skipped && stop.StopParcels.Count > 0)
        {
            return AuthServiceResult<RouteStopResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Stop has assigned parcels",
                $"Stop '{stop.StopName}' still has {stop.StopParcels.Count} assigned parcel(s). " +
                "Remove or reassign them before skipping the stop.");
        }

        var skippedOnActiveRoute =
            route.Status == RouteStatus.InProgress &&
            stop.Status != RouteStopStatus.Skipped &&
            request.Status == RouteStopStatus.Skipped;

        var ownsTransaction = _db.Database.IsRelational() && _db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await _db.Database.BeginTransactionAsync(ct) : null;

        var now = DateTimeOffset.UtcNow;
        var deliveredCount = 0;
        stop.Status = request.Status;
        if (request.Status == RouteStopStatus.Arrived)
        {
            stop.ActualArrival ??= request.ActualArrival ?? now;
        }
        else if (request.Status == RouteStopStatus.Completed)
        {
            stop.ActualArrival ??= request.ActualArrival ?? now;
            foreach (var sp in stop.StopParcels)
            {
                if (sp.Parcel.Status != ParcelStatus.Delivered &&
                    sp.Parcel.Status != ParcelStatus.Exception)
                {
                    sp.Parcel.Status = ParcelStatus.Delivered;
                    sp.Parcel.UpdatedAtUtc = DateTime.UtcNow;
                    deliveredCount++;
                }
            }
        }

        var allStopsFinished = route.Stops.Count > 0 &&
                               route.Stops.All(s => s.Status is RouteStopStatus.Completed or RouteStopStatus.Skipped);
        var anyStopCompleted = route.Stops.Any(s => s.Status == RouteStopStatus.Completed);
        var anyStopStarted = route.Stops.Any(s => s.Status is RouteStopStatus.Arrived or RouteStopStatus.Completed);

        if (allStopsFinished && anyStopCompleted)
        {
            route.Status = RouteStatus.Completed;
        }
        else if (route.Status == RouteStatus.Planned && anyStopStarted)
        {
            route.Status = RouteStatus.InProgress;
        }

        route.UpdatedAt = now;

        try
        {
            await _db.SaveChangesAsync(ct);

            if (deliveredCount > 0 && route.Truck is not null)
            {
                await _alerts.SyncTruckCapacityAlertAsync(route.Truck.TruckCode, ct);
            }

            if (skippedOnActiveRoute)
            {
                var alertResult = await _alerts.CreateAlertAsync(new CreateAlertRequest
                {
                    Category = AlertCategory.Route,
                    AlertType = AlertType.RouteStopSkipped,
                    Severity = AlertSeverity.Medium,
                    Title = $"Stop #{stop.SequenceNumber} ({stop.StopName}) skipped on route {route.RouteCode}",
                    Message = $"Stop '{stop.StopName}' (destination: {stop.Destination}) on active route '{route.RouteCode}' was marked Skipped.",
                    DedupeKey = $"RouteStopSkipped:{route.Id:D}:{stop.Id:D}",
                    RouteId = route.Id,
                    RouteStopId = stop.Id,
                    TruckId = route.TruckId,
                    ActorRole = UserRole.DeliveryDriver,
                    ActorUserId = userId,
                    ActorDisplayName = ctx.Driver.FullName
                }, ct);

                if (!alertResult.Succeeded)
                {
                    if (transaction is not null)
                        await transaction.RollbackAsync(ct);

                    return AuthServiceResult<RouteStopResponse>.Fail(
                        alertResult.StatusCode,
                        alertResult.ErrorTitle ?? "Stop skip alert failed",
                        alertResult.ErrorDetail ?? "Could not create route stop skipped alert.");
                }
            }

            if (transaction is not null)
                await transaction.CommitAsync(ct);
        }
        catch
        {
            if (transaction is not null)
                await transaction.RollbackAsync(ct);
            throw;
        }

        if (_notifications is not null)
        {
            var eventType = request.Status == RouteStopStatus.Completed ? "RouteStopCompleted" : "RouteStopUpdated";
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                eventType,
                "Route",
                route.Id,
                request.Status == RouteStopStatus.Completed
                    ? $"Stop {stop.StopName} completed on route {route.RouteCode} ({deliveredCount} parcel(s) delivered)."
                    : $"Stop {stop.StopName} updated to {stop.Status} on route {route.RouteCode}.",
                DateTime.UtcNow), ct);
        }

        var response = new RouteStopResponse
        {
            Id = stop.Id,
            RouteId = stop.RouteId,
            StopName = stop.StopName,
            Destination = stop.Destination,
            Address = stop.Address,
            SequenceNumber = stop.SequenceNumber,
            Status = stop.Status,
            EstimatedArrival = stop.EstimatedArrival,
            ActualArrival = stop.ActualArrival,
            ParcelCount = stop.StopParcels.Count,
            AssignedWeight = stop.StopParcels
                .Where(sp => sp.Parcel.Status != ParcelStatus.Delivered)
                .Sum(sp => sp.Parcel.Weight),
            Parcels = stop.StopParcels
                .OrderBy(sp => sp.Parcel.DeliverySequence)
                .ThenBy(sp => sp.Parcel.TrackingNumber)
                .Select(sp => new RouteStopParcelResponse
                {
                    ParcelId = sp.ParcelId,
                    TrackingNumber = sp.Parcel.TrackingNumber,
                    Destination = sp.Parcel.Destination,
                    Weight = sp.Parcel.Weight,
                    DeliverySequence = sp.Parcel.DeliverySequence,
                    Fragile = sp.Parcel.Fragile,
                    Status = sp.Parcel.Status,
                    AssignedAt = sp.AssignedAt
                })
                .ToList()
        };

        return AuthServiceResult<RouteStopResponse>.Ok(response);
    }

    public async Task<AuthServiceResult<AlertDetailResponse>> ReportDeliveryExceptionAsync(
        Guid userId,
        Guid claimDriverId,
        Guid routeId,
        Guid stopId,
        Guid parcelId,
        ReportDeliveryExceptionRequest request,
        CancellationToken ct = default)
    {
        var reason = request.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            return AuthServiceResult<AlertDetailResponse>.Fail(
                StatusCodes.Status400BadRequest,
                "Invalid delivery exception",
                "Reason is required when reporting a delivery exception.",
                ["Reason is required when reporting a delivery exception."]);
        }

        var (ctx, error) = await ResolveAuthenticatedDriverAsync(userId, claimDriverId, ct);
        if (error is not null)
            return AuthServiceResult<AlertDetailResponse>.Fail(error.StatusCode, error.ErrorTitle!, error.ErrorDetail!);

        if (ctx!.ActiveTruckId is null)
            return NotFoundRoute<AlertDetailResponse>(routeId);

        var truckId = ctx.ActiveTruckId.Value;

        var route = await _db.Routes
            .Include(r => r.Truck)
            .FirstOrDefaultAsync(r => r.Id == routeId && r.TruckId == truckId, ct);
        if (route is null)
            return NotFoundRoute<AlertDetailResponse>(routeId);

        if (route.Status is not (RouteStatus.Planned or RouteStatus.InProgress))
        {
            return AuthServiceResult<AlertDetailResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Route is closed",
                $"Cannot report a delivery exception on route '{route.RouteCode}' because its status is {route.Status}.");
        }

        var stop = await _db.RouteStops
            .FirstOrDefaultAsync(s => s.Id == stopId && s.RouteId == routeId, ct);
        if (stop is null)
        {
            return AuthServiceResult<AlertDetailResponse>.Fail(
                StatusCodes.Status404NotFound,
                "Stop not found",
                $"Stop '{stopId}' was not found on your assigned route.");
        }

        if (stop.Status is RouteStopStatus.Completed or RouteStopStatus.Skipped)
        {
            return AuthServiceResult<AlertDetailResponse>.Fail(
                StatusCodes.Status409Conflict,
                "Stop is closed",
                $"Cannot report a delivery exception on stop '{stop.StopName}' because its status is {stop.Status}.");
        }

        var assignment = await _db.RouteStopParcels
            .Include(sp => sp.Parcel)
            .FirstOrDefaultAsync(sp => sp.RouteStopId == stopId && sp.ParcelId == parcelId, ct);
        if (assignment is null)
        {
            return AuthServiceResult<AlertDetailResponse>.Fail(
                StatusCodes.Status404NotFound,
                "Parcel assignment not found",
                $"Parcel '{parcelId}' is not assigned to stop '{stopId}' on your assigned route.");
        }

        var ownsTransaction = _db.Database.IsRelational() && _db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await _db.Database.BeginTransactionAsync(ct) : null;

        AlertServiceResult<AlertDetailResponse> alertResult;
        try
        {
            assignment.Parcel.Status = ParcelStatus.Exception;
            assignment.Parcel.UpdatedAtUtc = DateTime.UtcNow;
            if (route.Status == RouteStatus.Planned)
                route.Status = RouteStatus.InProgress;
            route.UpdatedAt = DateTimeOffset.UtcNow;

            await _db.SaveChangesAsync(ct);

            alertResult = await _alerts.CreateAlertAsync(new CreateAlertRequest
            {
                Category = AlertCategory.Parcel,
                AlertType = AlertType.ParcelDeliveryException,
                Severity = AlertSeverity.High,
                Title = $"Delivery exception for parcel {assignment.Parcel.TrackingNumber}",
                Message = reason,
                DedupeKey = $"ParcelDeliveryException:{route.Id:D}:{stop.Id:D}:{assignment.Parcel.Id:D}",
                ParcelId = assignment.Parcel.Id,
                TruckId = route.TruckId,
                RouteId = route.Id,
                RouteStopId = stop.Id,
                ActorRole = UserRole.DeliveryDriver,
                ActorUserId = userId,
                ActorDisplayName = ctx.Driver.FullName
            }, ct);

            if (!alertResult.Succeeded)
            {
                if (transaction is not null)
                    await transaction.RollbackAsync(ct);
                return AuthServiceResult<AlertDetailResponse>.Fail(
                    alertResult.StatusCode,
                    alertResult.ErrorTitle ?? "Delivery exception failed",
                    alertResult.ErrorDetail ?? "Could not create delivery exception alert.");
            }

            if (transaction is not null)
                await transaction.CommitAsync(ct);
        }
        catch
        {
            if (transaction is not null)
                await transaction.RollbackAsync(ct);
            throw;
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "ParcelDeliveryException",
                "Parcel",
                assignment.Parcel.Id,
                $"Delivery exception reported for parcel {assignment.Parcel.TrackingNumber} on route {route.RouteCode}.",
                DateTime.UtcNow), ct);
        }

        return AuthServiceResult<AlertDetailResponse>.Ok(alertResult.Data!);
    }

    private async Task<(DriverPortalContext? Context, AuthServiceResult<object>? Error)> ResolveAuthenticatedDriverAsync(
        Guid userId,
        Guid claimDriverId,
        CancellationToken ct)
    {
        if (userId == Guid.Empty || claimDriverId == Guid.Empty)
        {
            return (null, AuthServiceResult<object>.Fail(
                StatusCodes.Status403Forbidden,
                "Invalid driver identity",
                "Your account does not have a valid linked fleet driver."));
        }

        var user = await _db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null || !user.IsActive || user.MustSetPassword ||
            user.DriverId != claimDriverId ||
            !await _rules.CanSignInAsync(user, ct))
        {
            return (null, AuthServiceResult<object>.Fail(
                StatusCodes.Status403Forbidden,
                "Driver access denied",
                "Your driver account or linked fleet driver is inactive or no longer valid."));
        }

        var driver = await _db.Drivers
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == claimDriverId && d.IsActive, ct);

        if (driver is null)
        {
            return (null, AuthServiceResult<object>.Fail(
                StatusCodes.Status403Forbidden,
                "Driver access denied",
                "Your linked fleet driver record is inactive or missing."));
        }

        var activeTruckId = await _db.DriverAssignments
            .AsNoTracking()
            .Where(a => a.DriverId == driver.Id && a.IsActive)
            .Select(a => (Guid?)a.TruckId)
            .FirstOrDefaultAsync(ct);

        return (new DriverPortalContext(user, driver, activeTruckId), null);
    }

    private static AuthServiceResult<T> NotFoundRoute<T>(Guid routeId) =>
        AuthServiceResult<T>.Fail(
            StatusCodes.Status404NotFound,
            "Route not found",
            $"Route '{routeId}' was not found for your active truck assignment.");

    private sealed record DriverPortalContext(ApplicationUser User, Driver Driver, Guid? ActiveTruckId);
}
