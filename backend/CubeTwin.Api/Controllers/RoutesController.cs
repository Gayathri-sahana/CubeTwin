using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using RouteEntity = CubeTwin.Api.Models.Route;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = AuthPolicies.OperationsStaffOrAdmin)]
public class RoutesController : ControllerBase
{
    private readonly CubeTwinDbContext _db;
    private readonly IAlertService _alerts;
    private readonly IControlTowerNotificationService? _notifications;

    public RoutesController(
        CubeTwinDbContext db,
        IAlertService alerts,
        IControlTowerNotificationService? notifications = null)
    {
        _db = db;
        _alerts = alerts;
        _notifications = notifications;
    }

    // GET /api/routes
    [HttpGet]
    public async Task<ActionResult<List<RouteSummaryResponse>>> GetAll()
    {
        return await ToSummaryResponses(_db.Routes.AsNoTracking())
            .OrderByDescending(r => r.CreatedAt)
            .ThenBy(r => r.RouteCode)
            .ToListAsync();
    }

    // GET /api/routes/{id}
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RouteDetailResponse>> GetById(Guid id)
    {
        var route = await GetDetailResponse(id);
        if (route is null) return NotFound(RouteNotFoundProblem(id));
        return route;
    }

    // POST /api/routes
    [HttpPost]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<RouteDetailResponse>> Create(CreateRouteRequest request)
    {
        var status = request.Status ?? RouteStatus.Planned;
        if (!Enum.IsDefined(status))
        {
            ModelState.AddModelError(nameof(request.Status),
                "Status must be one of: Planned, InProgress, Completed, Cancelled.");
            return ValidationProblem(ModelState);
        }
        if (!IsActiveRouteStatus(status))
        {
            ModelState.AddModelError(nameof(request.Status),
                "A new route must start with status Planned or InProgress.");
            return ValidationProblem(ModelState);
        }

        var code = request.RouteCode.Trim().ToUpperInvariant();
        if (await RouteCodeExists(code, null))
            return ConflictProblem("Duplicate route code", $"A route with code '{code}' already exists.");

        var truckId = request.TruckId!.Value;
        await using var transaction = await BeginRelationalTransactionAsync();
        await LockTruckRowAsync(truckId);

        var (truckError, _) = await ValidateTruckForRoute(truckId, status, null, currentRouteWeight: 0);
        if (truckError is not null)
        {
            if (transaction is not null) await transaction.RollbackAsync();
            return truckError;
        }

        var now = DateTimeOffset.UtcNow;
        var route = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = code,
            RouteName = request.RouteName.Trim(),
            TruckId = truckId,
            Status = status,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.Routes.Add(route);
        try
        {
            await _db.SaveChangesAsync();
            if (transaction is not null)
                await transaction.CommitAsync();
        }
        catch (DbUpdateException)
        {
            if (transaction is not null)
                await transaction.RollbackAsync();
            if (await RouteCodeExists(code, null))
                return ConflictProblem("Duplicate route code", $"A route with code '{code}' already exists.");
            throw;
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "RouteCreated",
                "Route",
                route.Id,
                $"Route {route.RouteCode} created (status: {route.Status}).",
                DateTime.UtcNow));
        }

        var detail = await GetDetailResponse(route.Id);
        return CreatedAtAction(nameof(GetById), new { id = route.Id }, detail);
    }

    // PUT /api/routes/{id}
    [HttpPut("{id:guid}")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<RouteDetailResponse>> Update(Guid id, UpdateRouteRequest request)
    {
        if (request.Status is null || !Enum.IsDefined(request.Status.Value))
        {
            ModelState.AddModelError(nameof(request.Status),
                "Status must be one of: Planned, InProgress, Completed, Cancelled.");
            return ValidationProblem(ModelState);
        }

        var route = await _db.Routes.FirstOrDefaultAsync(r => r.Id == id);
        if (route is null) return NotFound(RouteNotFoundProblem(id));

        if (!IsActiveRouteStatus(route.Status))
        {
            return ConflictProblem("Route is closed",
                $"Route '{route.RouteCode}' is {route.Status} and cannot be modified.");
        }

        var nextStatus = request.Status.Value;
        var transitionError = ValidateRouteStatusTransition(route.Status, nextStatus);
        if (transitionError is not null) return transitionError;

        if (nextStatus == RouteStatus.Completed)
        {
            var stopStatuses = await _db.RouteStops
                .AsNoTracking()
                .Where(s => s.RouteId == id)
                .Select(s => s.Status)
                .ToListAsync();

            var incompleteStops = stopStatuses.Count(s => s is RouteStopStatus.Pending or RouteStopStatus.Arrived);
            if (incompleteStops > 0)
            {
                return ConflictProblem("Route has incomplete stops",
                    $"Route '{route.RouteCode}' still has {incompleteStops} stop(s) in Pending or Arrived status. " +
                    "Mark all stops Completed or Skipped before completing the route.");
            }

            if (stopStatuses.Count > 0 && !stopStatuses.Any(s => s == RouteStopStatus.Completed))
            {
                return ConflictProblem("Route has no completed stops",
                    $"Route '{route.RouteCode}' cannot be marked Completed because all stops are Skipped. " +
                    "Cancel the route or add a delivery stop instead.");
            }
        }

        var code = request.RouteCode.Trim().ToUpperInvariant();
        if (await RouteCodeExists(code, id))
            return ConflictProblem("Duplicate route code", $"A route with code '{code}' already exists.");

        var truckId = request.TruckId!.Value;
        var previousTruckId = route.TruckId;
        if (truckId != route.TruckId)
        {
            var assignedParcelCount = await _db.RouteStopParcels
                .CountAsync(sp => sp.RouteStop.RouteId == id);
            if (assignedParcelCount > 0)
            {
                return ConflictProblem("Route has assigned parcels",
                    $"Route '{route.RouteCode}' has {assignedParcelCount} assigned parcel(s). " +
                    "Remove all parcel assignments before changing the route's truck.");
            }
        }

        var cancelledAfterDispatch =
            route.Status == RouteStatus.InProgress && nextStatus == RouteStatus.Cancelled;

        await using var transaction = await BeginRelationalTransactionAsync();
        await LockTruckRowsAsync([previousTruckId, truckId]);

        if (nextStatus == RouteStatus.Cancelled)
        {
            var confirmedPlanCode = await _db.LoadingPlans
                .AsNoTracking()
                .Where(lp => lp.RouteId == route.Id &&
                             (lp.Status == LoadingPlanStatus.Confirmed || lp.Status == LoadingPlanStatus.Dispatched))
                .Select(lp => lp.PlanCode)
                .FirstOrDefaultAsync();

            if (confirmedPlanCode is not null)
            {
                if (transaction is not null) await transaction.RollbackAsync();
                return ConflictProblem("Route has confirmed loading plans",
                    $"Route '{route.RouteCode}' cannot be cancelled because loading plan '{confirmedPlanCode}' is already confirmed/dispatched for this route.");
            }
        }

        var currentRouteWeight = await GetRouteAssignedWeight(id);
        var (truckError, _) = await ValidateTruckForRoute(truckId, nextStatus, id, currentRouteWeight);
        if (truckError is not null)
        {
            if (transaction is not null) await transaction.RollbackAsync();
            return truckError;
        }

        route.RouteCode = code;
        route.RouteName = request.RouteName.Trim();
        route.TruckId = truckId;
        route.Status = nextStatus;
        route.UpdatedAt = DateTimeOffset.UtcNow;

        try
        {
            await _db.SaveChangesAsync();
            if (cancelledAfterDispatch)
            {
                await _alerts.CreateAlertAsync(new CreateAlertRequest
                {
                    Category = AlertCategory.Route,
                    AlertType = AlertType.RouteCancelledAfterDispatch,
                    Severity = AlertSeverity.High,
                    Title = $"Route {route.RouteCode} cancelled after dispatch",
                    Message = $"In-progress route '{route.RouteCode}' ({route.RouteName}) was cancelled after dispatch.",
                    DedupeKey = $"RouteCancelledAfterDispatch:{route.Id:D}",
                    RouteId = route.Id,
                    TruckId = route.TruckId
                });
            }
            if (transaction is not null)
                await transaction.CommitAsync();
        }
        catch (DbUpdateException)
        {
            if (transaction is not null)
                await transaction.RollbackAsync();

            if (await RouteCodeExists(code, id))
                return ConflictProblem("Duplicate route code", $"A route with code '{code}' already exists.");
            throw;
        }

        if (_notifications is not null)
        {
            var eventType = nextStatus == RouteStatus.Cancelled ? "RouteCancelled" : "RouteUpdated";
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                eventType,
                "Route",
                route.Id,
                nextStatus == RouteStatus.Cancelled
                    ? $"Route {route.RouteCode} cancelled."
                    : $"Route {route.RouteCode} updated (status: {route.Status}).",
                DateTime.UtcNow));
        }

        return (await GetDetailResponse(id))!;
    }

    // DELETE /api/routes/{id}
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<IActionResult> Delete(Guid id)
    {
        var route = await _db.Routes.FirstOrDefaultAsync(r => r.Id == id);
        if (route is null) return NotFound(RouteNotFoundProblem(id));

        if (route.Status != RouteStatus.Planned)
        {
            return ConflictProblem("Route cannot be deleted",
                "Only Planned routes can be deleted. Completed and Cancelled routes are retained for operational history.");
        }

        var stopCount = await _db.RouteStops.CountAsync(s => s.RouteId == id);
        if (stopCount > 0)
        {
            return ConflictProblem("Route has stops",
                $"Route '{route.RouteCode}' still has {stopCount} stop(s). Remove all stops before deleting the route.");
        }

        _db.Routes.Remove(route);
        await _db.SaveChangesAsync();

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "RouteDeleted",
                "Route",
                route.Id,
                $"Route {route.RouteCode} deleted.",
                DateTime.UtcNow));
        }

        return NoContent();
    }

    // POST /api/routes/{routeId}/stops
    [HttpPost("{routeId:guid}/stops")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<RouteStopResponse>> AddStop(Guid routeId, CreateRouteStopRequest request)
    {
        var status = request.Status ?? RouteStopStatus.Pending;
        if (!Enum.IsDefined(status))
        {
            ModelState.AddModelError(nameof(request.Status),
                "Status must be one of: Pending, Arrived, Completed, Skipped.");
            return ValidationProblem(ModelState);
        }
        if (status == RouteStopStatus.Completed || status == RouteStopStatus.Skipped)
        {
            ModelState.AddModelError(nameof(request.Status),
                "A new stop must start with status Pending or Arrived.");
            return ValidationProblem(ModelState);
        }

        var route = await _db.Routes.FirstOrDefaultAsync(r => r.Id == routeId);
        if (route is null) return NotFound(RouteNotFoundProblem(routeId));

        if (!IsActiveRouteStatus(route.Status))
        {
            return ConflictProblem("Route is closed",
                $"Cannot add stops to route '{route.RouteCode}' because its status is {route.Status}.");
        }

        if (await SequenceExists(routeId, request.SequenceNumber, null))
        {
            return ConflictProblem("Duplicate stop sequence number",
                $"Route '{route.RouteCode}' already has a stop with sequence number {request.SequenceNumber}.");
        }

        var stop = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = routeId,
            StopName = request.StopName.Trim(),
            Destination = request.Destination.Trim(),
            Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim(),
            SequenceNumber = request.SequenceNumber,
            Status = status,
            EstimatedArrival = request.EstimatedArrival,
            ActualArrival = request.ActualArrival
        };

        _db.RouteStops.Add(stop);
        if (route.Status == RouteStatus.Planned && status == RouteStopStatus.Arrived)
        {
            route.Status = RouteStatus.InProgress;
        }
        route.UpdatedAt = DateTimeOffset.UtcNow;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            if (await SequenceExists(routeId, request.SequenceNumber, null))
            {
                return ConflictProblem("Duplicate stop sequence number",
                    $"Route '{route.RouteCode}' already has a stop with sequence number {request.SequenceNumber}.");
            }
            throw;
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "RouteStopCreated",
                "Route",
                route.Id,
                $"Stop {stop.StopName} (#{stop.SequenceNumber}) added to route {route.RouteCode}.",
                DateTime.UtcNow));
        }

        var response = await GetStopResponse(stop.Id);
        return Created($"/api/routes/{routeId}/stops/{stop.Id}", response);
    }

    // PUT /api/routes/{routeId}/stops/{stopId}
    [HttpPut("{routeId:guid}/stops/{stopId:guid}")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<RouteStopResponse>> UpdateStop(
        Guid routeId, Guid stopId, UpdateRouteStopRequest request)
    {
        if (request.Status is null || !Enum.IsDefined(request.Status.Value))
        {
            ModelState.AddModelError(nameof(request.Status),
                "Status must be one of: Pending, Arrived, Completed, Skipped.");
            return ValidationProblem(ModelState);
        }

        var route = await _db.Routes
            .Include(r => r.Truck)
            .FirstOrDefaultAsync(r => r.Id == routeId);
        if (route is null) return NotFound(RouteNotFoundProblem(routeId));

        if (!IsActiveRouteStatus(route.Status))
        {
            return ConflictProblem("Route is closed",
                $"Cannot update stops on route '{route.RouteCode}' because its status is {route.Status}.");
        }

        var stop = await _db.RouteStops.FirstOrDefaultAsync(s => s.Id == stopId && s.RouteId == routeId);
        if (stop is null) return NotFound(StopNotFoundProblem(routeId, stopId));

        if (stop.Status == RouteStopStatus.Completed || stop.Status == RouteStopStatus.Skipped)
        {
            return ConflictProblem("Stop is closed",
                $"Stop '{stop.StopName}' is {stop.Status} and cannot be modified.");
        }

        var nextStatus = request.Status.Value;
        var transitionError = ValidateStopStatusTransition(stop.Status, nextStatus);
        if (transitionError is not null) return transitionError;

        if (nextStatus == RouteStopStatus.Completed && stop.Status != RouteStopStatus.Completed)
        {
            var blockingStop = await _db.RouteStops
                .AsNoTracking()
                .Where(s => s.RouteId == routeId &&
                            s.SequenceNumber < stop.SequenceNumber &&
                            (s.Status == RouteStopStatus.Pending || s.Status == RouteStopStatus.Arrived))
                .OrderBy(s => s.SequenceNumber)
                .Select(s => new { s.SequenceNumber, s.StopName, s.Status })
                .FirstOrDefaultAsync();

            if (blockingStop is not null)
            {
                return ConflictProblem("Out-of-order stop completion",
                    $"Stop #{stop.SequenceNumber} ({stop.StopName}) cannot be completed while preceding stop " +
                    $"#{blockingStop.SequenceNumber} ({blockingStop.StopName}) is still {blockingStop.Status}. " +
                    "Complete or explicitly skip preceding stops first.");
            }
        }

        if (await SequenceExists(routeId, request.SequenceNumber, stopId))
        {
            return ConflictProblem("Duplicate stop sequence number",
                $"Route '{route.RouteCode}' already has another stop with sequence number {request.SequenceNumber}.");
        }

        if (request.SequenceNumber != stop.SequenceNumber)
        {
            var stopParcelIds = await _db.RouteStopParcels
                .AsNoTracking()
                .Where(sp => sp.RouteStopId == stopId)
                .Select(sp => sp.ParcelId)
                .ToListAsync();

            if (stopParcelIds.Count > 0)
            {
                var lockedPlanCode = await _db.LoadingPlanItems
                    .AsNoTracking()
                    .Where(i =>
                        i.IsPlaced &&
                        stopParcelIds.Contains(i.ParcelId) &&
                        (i.LoadingPlan!.RouteId == routeId || i.LoadingPlan.TruckId == route.TruckId) &&
                        (i.LoadingPlan.Status == LoadingPlanStatus.Confirmed || i.LoadingPlan.Status == LoadingPlanStatus.Dispatched))
                    .Select(i => i.LoadingPlan!.PlanCode)
                    .FirstOrDefaultAsync();

                if (lockedPlanCode is not null)
                {
                    return ConflictProblem("Stop is locked by confirmed loading plan",
                        $"Cannot resequence stop '{stop.StopName}' because its parcels are already packed in loading plan '{lockedPlanCode}'.");
                }
            }
        }

        if (nextStatus == RouteStopStatus.Skipped)
        {
            var stopParcelCount = await _db.RouteStopParcels.CountAsync(sp => sp.RouteStopId == stopId);
            if (stopParcelCount > 0)
            {
                return ConflictProblem("Stop has assigned parcels",
                    $"Stop '{stop.StopName}' still has {stopParcelCount} assigned parcel(s). " +
                    "Remove or reassign them before skipping the stop.");
            }
        }

        var skippedOnActiveRoute =
            route.Status == RouteStatus.InProgress &&
            stop.Status != RouteStopStatus.Skipped &&
            nextStatus == RouteStopStatus.Skipped;

        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync()
            : null;

        var previousStopDestination = stop.Destination;
        var previousStopSequence = stop.SequenceNumber;

        stop.StopName = request.StopName.Trim();
        stop.Destination = request.Destination.Trim();
        stop.Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
        stop.SequenceNumber = request.SequenceNumber;
        stop.Status = nextStatus;
        stop.EstimatedArrival = request.EstimatedArrival;
        stop.ActualArrival = request.ActualArrival;

        var destinationOrSequenceChanged =
            !string.Equals(previousStopDestination, stop.Destination, StringComparison.Ordinal) ||
            previousStopSequence != stop.SequenceNumber;

        // Keep assigned non-delivered parcels synchronized with stop destination/sequence,
        // and transition assigned parcels to Delivered when a stop completes.
        var deliveredCount = 0;
        if (nextStatus == RouteStopStatus.Completed || destinationOrSequenceChanged)
        {
            var assignedParcels = await _db.RouteStopParcels
                .Where(sp => sp.RouteStopId == stopId)
                .Select(sp => sp.Parcel)
                .ToListAsync();

            foreach (var assignedParcel in assignedParcels)
            {
                var parcelUpdated = false;
                if (destinationOrSequenceChanged && assignedParcel.Status != ParcelStatus.Delivered)
                {
                    assignedParcel.Destination = stop.Destination;
                    assignedParcel.DeliverySequence = stop.SequenceNumber;
                    parcelUpdated = true;
                }

                // Preserve driver-reported Exception status and keep its ParcelDeliveryException alert active.
                if (nextStatus == RouteStopStatus.Completed &&
                    assignedParcel.Status != ParcelStatus.Delivered &&
                    assignedParcel.Status != ParcelStatus.Exception)
                {
                    assignedParcel.Status = ParcelStatus.Delivered;
                    deliveredCount++;
                    parcelUpdated = true;
                }

                if (parcelUpdated)
                {
                    assignedParcel.UpdatedAtUtc = DateTime.UtcNow;
                }
            }
        }

        // Automatically synchronize parent route status based on all stop statuses.
        var otherStopStatuses = await _db.RouteStops
            .AsNoTracking()
            .Where(s => s.RouteId == routeId && s.Id != stopId)
            .Select(s => s.Status)
            .ToListAsync();
        var allStatuses = otherStopStatuses.Append(nextStatus).ToList();
        var allStopsFinished = allStatuses.Count > 0 &&
                               allStatuses.All(s => s is RouteStopStatus.Completed or RouteStopStatus.Skipped);
        var anyStopCompleted = allStatuses.Any(s => s == RouteStopStatus.Completed);
        var anyStopStarted = allStatuses.Any(s => s is RouteStopStatus.Arrived or RouteStopStatus.Completed);

        if (allStopsFinished && anyStopCompleted)
        {
            route.Status = RouteStatus.Completed;
        }
        else if (route.Status == RouteStatus.Planned && anyStopStarted)
        {
            route.Status = RouteStatus.InProgress;
        }

        route.UpdatedAt = DateTimeOffset.UtcNow;

        try
        {
            await _db.SaveChangesAsync();
            if (deliveredCount > 0 && route.Truck is not null)
            {
                await _alerts.SyncTruckCapacityAlertAsync(route.Truck.TruckCode);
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
                    TruckId = route.TruckId
                });

                if (!alertResult.Succeeded)
                {
                    if (transaction is not null)
                        await transaction.RollbackAsync();
                    return StatusCode(alertResult.StatusCode, new ProblemDetails
                    {
                        Status = alertResult.StatusCode,
                        Title = alertResult.ErrorTitle ?? "Could not create route stop skipped alert",
                        Detail = alertResult.ErrorDetail
                    });
                }
            }
            if (transaction is not null)
                await transaction.CommitAsync();
        }
        catch (DbUpdateException)
        {
            if (transaction is not null)
                await transaction.RollbackAsync();
            if (await SequenceExists(routeId, request.SequenceNumber, stopId))
            {
                return ConflictProblem("Duplicate stop sequence number",
                    $"Route '{route.RouteCode}' already has another stop with sequence number {request.SequenceNumber}.");
            }
            throw;
        }
        catch
        {
            if (transaction is not null)
                await transaction.RollbackAsync();
            throw;
        }

        if (_notifications is not null)
        {
            var eventType = nextStatus == RouteStopStatus.Completed ? "RouteStopCompleted" : "RouteStopUpdated";
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                eventType,
                "Route",
                route.Id,
                nextStatus == RouteStopStatus.Completed
                    ? $"Stop {stop.StopName} completed on route {route.RouteCode} ({deliveredCount} parcel(s) delivered)."
                    : $"Stop {stop.StopName} updated to {stop.Status} on route {route.RouteCode}.",
                DateTime.UtcNow));
        }

        return (await GetStopResponse(stop.Id))!;
    }

    // DELETE /api/routes/{routeId}/stops/{stopId}
    [HttpDelete("{routeId:guid}/stops/{stopId:guid}")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<IActionResult> DeleteStop(Guid routeId, Guid stopId)
    {
        var route = await _db.Routes.FirstOrDefaultAsync(r => r.Id == routeId);
        if (route is null) return NotFound(RouteNotFoundProblem(routeId));

        if (route.Status != RouteStatus.Planned)
        {
            return ConflictProblem("Stop cannot be deleted",
                $"Stops can only be deleted while route '{route.RouteCode}' is Planned (current status: {route.Status}).");
        }

        var stop = await _db.RouteStops.FirstOrDefaultAsync(s => s.Id == stopId && s.RouteId == routeId);
        if (stop is null) return NotFound(StopNotFoundProblem(routeId, stopId));

        if (stop.Status == RouteStopStatus.Arrived || stop.Status == RouteStopStatus.Completed)
        {
            return ConflictProblem("Stop cannot be deleted",
                $"Stop '{stop.StopName}' has status {stop.Status} and cannot be deleted.");
        }

        var parcelCount = await _db.RouteStopParcels.CountAsync(sp => sp.RouteStopId == stopId);
        if (parcelCount > 0)
        {
            return ConflictProblem("Stop has assigned parcels",
                $"Stop '{stop.StopName}' still has {parcelCount} assigned parcel(s). " +
                "Remove parcel assignments before deleting the stop.");
        }

        _db.RouteStops.Remove(stop);
        route.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync();

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "RouteStopDeleted",
                "Route",
                route.Id,
                $"Stop {stop.StopName} removed from route {route.RouteCode}.",
                DateTime.UtcNow));
        }

        return NoContent();
    }

    // POST /api/routes/{routeId}/stops/{stopId}/parcels/{parcelId}
    [HttpPost("{routeId:guid}/stops/{stopId:guid}/parcels/{parcelId:guid}")]
    [ValidateCsrf]
    public async Task<ActionResult<RouteStopParcelResponse>> AssignParcel(
        Guid routeId, Guid stopId, Guid parcelId)
    {
        var route = await _db.Routes
            .Include(r => r.Truck)
            .FirstOrDefaultAsync(r => r.Id == routeId);
        if (route is null) return NotFound(RouteNotFoundProblem(routeId));

        if (!IsActiveRouteStatus(route.Status))
        {
            return ConflictProblem("Route is closed",
                $"Cannot assign parcels on route '{route.RouteCode}' because its status is {route.Status}.");
        }

        var stop = await _db.RouteStops.FirstOrDefaultAsync(s => s.Id == stopId && s.RouteId == routeId);
        if (stop is null) return NotFound(StopNotFoundProblem(routeId, stopId));

        if (stop.Status == RouteStopStatus.Completed || stop.Status == RouteStopStatus.Skipped)
        {
            return ConflictProblem("Stop is closed",
                $"Cannot assign parcels to stop '{stop.StopName}' because its status is {stop.Status}.");
        }

        var parcel = await _db.Parcels.FirstOrDefaultAsync(p => p.Id == parcelId);
        if (parcel is null)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Parcel not found",
                Detail = $"No parcel exists with id '{parcelId}'."
            });
        }

        if (parcel.Status == ParcelStatus.Delivered)
        {
            return ConflictProblem("Parcel already delivered",
                $"Parcel '{parcel.TrackingNumber}' is already Delivered and cannot be assigned to a route stop.");
        }

        if (!string.IsNullOrWhiteSpace(parcel.TruckId) &&
            !string.Equals(parcel.TruckId, route.Truck.TruckCode, StringComparison.OrdinalIgnoreCase))
        {
            return ConflictProblem("Parcel truck mismatch",
                $"Parcel '{parcel.TrackingNumber}' is assigned to truck '{parcel.TruckId}', " +
                $"which does not match route '{route.RouteCode}' truck '{route.Truck.TruckCode}'.");
        }

        await using var transaction = await BeginRelationalTransactionAsync();
        await LockTruckRowAsync(route.TruckId);

        var alreadyOnStop = await _db.RouteStopParcels
            .AnyAsync(sp => sp.RouteStopId == stopId && sp.ParcelId == parcelId);
        if (alreadyOnStop)
        {
            if (transaction is not null) await transaction.RollbackAsync();
            return ConflictProblem("Parcel already assigned",
                $"Parcel '{parcel.TrackingNumber}' is already assigned to stop '{stop.StopName}'.");
        }

        var activeConflict = await _db.RouteStopParcels
            .AsNoTracking()
            .Where(sp => sp.ParcelId == parcelId &&
                         (sp.RouteStop.RouteId == routeId ||
                          ((sp.RouteStop.Route.Status == RouteStatus.Planned ||
                            sp.RouteStop.Route.Status == RouteStatus.InProgress) &&
                           (sp.RouteStop.Status == RouteStopStatus.Pending ||
                            sp.RouteStop.Status == RouteStopStatus.Arrived))))
            .Select(sp => new
            {
                RouteCode = sp.RouteStop.Route.RouteCode,
                StopName = sp.RouteStop.StopName
            })
            .FirstOrDefaultAsync();

        if (activeConflict is not null)
        {
            if (transaction is not null) await transaction.RollbackAsync();
            return ConflictProblem("Parcel already assigned to an active stop",
                $"Parcel '{parcel.TrackingNumber}' is already assigned to stop '{activeConflict.StopName}' " +
                $"on route '{activeConflict.RouteCode}'.");
        }

        // Validate against the truck's total active (non-Delivered) load across all routes and assignments.
        var activeTruckOtherWeight = await _db.Parcels
            .Where(p => p.TruckId == route.Truck.TruckCode && p.Status != ParcelStatus.Delivered && p.Id != parcel.Id)
            .SumAsync(p => p.Weight);

        if (activeTruckOtherWeight + parcel.Weight > route.Truck.MaxWeightCapacity)
        {
            if (transaction is not null) await transaction.RollbackAsync();
            var remaining = Math.Max(0, route.Truck.MaxWeightCapacity - activeTruckOtherWeight);
            return ConflictProblem("Truck capacity exceeded",
                $"Route '{route.RouteCode}' (truck '{route.Truck.TruckCode}') has {remaining} kg of capacity left " +
                $"(max {route.Truck.MaxWeightCapacity} kg), but parcel '{parcel.TrackingNumber}' weighs {parcel.Weight} kg.");
        }

        var assignment = new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stopId,
            ParcelId = parcelId,
            AssignedAt = DateTimeOffset.UtcNow
        };

        if (string.IsNullOrWhiteSpace(parcel.TruckId))
        {
            parcel.TruckId = route.Truck.TruckCode;
        }
        parcel.Destination = stop.Destination;
        parcel.DeliverySequence = stop.SequenceNumber;
        parcel.UpdatedAtUtc = DateTime.UtcNow;

        _db.RouteStopParcels.Add(assignment);
        route.UpdatedAt = DateTimeOffset.UtcNow;

        try
        {
            await _db.SaveChangesAsync();
            await _alerts.SyncTruckCapacityAlertAsync(route.Truck.TruckCode);
            await _alerts.ResolveActiveAlertByDedupeKeyAsync(
                $"IncompleteParcelInformation:{parcel.Id:D}",
                $"Parcel '{parcel.TrackingNumber}' was assigned to stop '{stop.StopName}' on route '{route.RouteCode}' (truck '{route.Truck.TruckCode}').");
            if (transaction is not null)
                await transaction.CommitAsync();
        }
        catch (DbUpdateException)
        {
            if (transaction is not null)
                await transaction.RollbackAsync();
            if (await _db.RouteStopParcels.AnyAsync(sp => sp.RouteStopId == stopId && sp.ParcelId == parcelId))
            {
                return ConflictProblem("Parcel already assigned",
                    $"Parcel '{parcel.TrackingNumber}' is already assigned to stop '{stop.StopName}'.");
            }
            throw;
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "RouteParcelAssigned",
                "Route",
                route.Id,
                $"Parcel {parcel.TrackingNumber} assigned to stop {stop.StopName} on route {route.RouteCode}.",
                DateTime.UtcNow));
        }

        var response = new RouteStopParcelResponse
        {
            ParcelId = parcel.Id,
            TrackingNumber = parcel.TrackingNumber,
            Destination = parcel.Destination,
            Weight = parcel.Weight,
            DeliverySequence = parcel.DeliverySequence,
            Fragile = parcel.Fragile,
            Status = parcel.Status,
            AssignedAt = assignment.AssignedAt
        };

        return Created($"/api/routes/{routeId}/stops/{stopId}/parcels/{parcelId}", response);
    }

    // DELETE /api/routes/{routeId}/stops/{stopId}/parcels/{parcelId}
    [HttpDelete("{routeId:guid}/stops/{stopId:guid}/parcels/{parcelId:guid}")]
    [ValidateCsrf]
    public async Task<IActionResult> UnassignParcel(Guid routeId, Guid stopId, Guid parcelId)
    {
        var route = await _db.Routes.FirstOrDefaultAsync(r => r.Id == routeId);
        if (route is null) return NotFound(RouteNotFoundProblem(routeId));

        if (!IsActiveRouteStatus(route.Status))
        {
            return ConflictProblem("Route is closed",
                $"Cannot remove parcel assignments from route '{route.RouteCode}' because its status is {route.Status}.");
        }

        var stop = await _db.RouteStops.FirstOrDefaultAsync(s => s.Id == stopId && s.RouteId == routeId);
        if (stop is null) return NotFound(StopNotFoundProblem(routeId, stopId));

        if (stop.Status == RouteStopStatus.Completed)
        {
            return ConflictProblem("Stop is completed",
                $"Cannot remove parcel assignments from completed stop '{stop.StopName}'.");
        }

        var assignment = await _db.RouteStopParcels
            .Include(sp => sp.Parcel)
            .FirstOrDefaultAsync(sp => sp.RouteStopId == stopId && sp.ParcelId == parcelId);
        if (assignment is null)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Parcel assignment not found",
                Detail = $"Parcel '{parcelId}' is not assigned to stop '{stopId}' on route '{routeId}'."
            });
        }

        var previousTruckCode = assignment.Parcel.TruckId;
        var clearedTruckAssignment = false;

        if (assignment.Parcel.Status != ParcelStatus.Delivered)
        {
            var confirmedPlanCode = await _db.LoadingPlanItems
                .AsNoTracking()
                .Where(i =>
                    i.IsPlaced &&
                    i.ParcelId == parcelId &&
                    (i.LoadingPlan!.RouteId == routeId || i.LoadingPlan.TruckId == route.TruckId) &&
                    (i.LoadingPlan.Status == LoadingPlanStatus.Confirmed || i.LoadingPlan.Status == LoadingPlanStatus.Dispatched))
                .Select(i => i.LoadingPlan!.PlanCode)
                .FirstOrDefaultAsync();

            if (confirmedPlanCode is not null)
            {
                return ConflictProblem("Parcel is locked in a confirmed loading plan",
                    $"Parcel '{assignment.Parcel.TrackingNumber}' is already placed in loading plan '{confirmedPlanCode}' and cannot be unassigned from this stop.");
            }

            // If the parcel has not been loaded/confirmed into any plan yet, release its pre-assigned TruckId.
            if (assignment.Parcel.Status == ParcelStatus.Received)
            {
                var hasDraftPlacement = await _db.LoadingPlanItems
                    .AsNoTracking()
                    .AnyAsync(i =>
                        i.IsPlaced &&
                        i.ParcelId == parcelId &&
                        i.LoadingPlan!.TruckId == route.TruckId &&
                        i.LoadingPlan.Status == LoadingPlanStatus.Draft);

                if (!hasDraftPlacement && !string.IsNullOrWhiteSpace(assignment.Parcel.TruckId))
                {
                    assignment.Parcel.TruckId = null;
                    assignment.Parcel.UpdatedAtUtc = DateTime.UtcNow;
                    clearedTruckAssignment = true;
                }
            }
        }

        await using var transaction = await BeginRelationalTransactionAsync();
        try
        {
            _db.RouteStopParcels.Remove(assignment);
            route.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync();
            if (clearedTruckAssignment && !string.IsNullOrWhiteSpace(previousTruckCode))
            {
                await _alerts.SyncTruckCapacityAlertAsync(previousTruckCode);
            }
            if (transaction is not null)
                await transaction.CommitAsync();
        }
        catch
        {
            if (transaction is not null)
                await transaction.RollbackAsync();
            throw;
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "RouteParcelUnassigned",
                "Route",
                route.Id,
                $"Parcel unassigned from stop {stop.StopName} on route {route.RouteCode}.",
                DateTime.UtcNow));
        }

        return NoContent();
    }

    // POST /api/routes/{routeId}/stops/{stopId}/parcels/{parcelId}/delivery-exception
    // Driver-reported unsuccessful delivery workflow: marks the parcel as Exception
    // and raises a deduplicated ParcelDeliveryException alert atomically.
    [HttpPost("{routeId:guid}/stops/{stopId:guid}/parcels/{parcelId:guid}/delivery-exception")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<AlertDetailResponse>> ReportDeliveryException(
        Guid routeId, Guid stopId, Guid parcelId, ReportDeliveryExceptionRequest request)
    {
        var reason = request.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            ModelState.AddModelError(nameof(request.Reason),
                "Reason is required when reporting a delivery exception.");
            return ValidationProblem(ModelState);
        }

        var route = await _db.Routes.FirstOrDefaultAsync(r => r.Id == routeId);
        if (route is null) return NotFound(RouteNotFoundProblem(routeId));

        if (!IsActiveRouteStatus(route.Status))
        {
            return ConflictProblem("Route is closed",
                $"Cannot report a delivery exception on route '{route.RouteCode}' because its status is {route.Status}.");
        }

        var stop = await _db.RouteStops.FirstOrDefaultAsync(s => s.Id == stopId && s.RouteId == routeId);
        if (stop is null) return NotFound(StopNotFoundProblem(routeId, stopId));

        if (stop.Status == RouteStopStatus.Completed || stop.Status == RouteStopStatus.Skipped)
        {
            return ConflictProblem("Stop is closed",
                $"Cannot report a delivery exception on stop '{stop.StopName}' because its status is {stop.Status}.");
        }

        var assignment = await _db.RouteStopParcels
            .Include(sp => sp.Parcel)
            .FirstOrDefaultAsync(sp => sp.RouteStopId == stopId && sp.ParcelId == parcelId);
        if (assignment is null)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Parcel assignment not found",
                Detail = $"Parcel '{parcelId}' is not assigned to stop '{stopId}' on route '{routeId}'."
            });
        }

        await using var transaction = await BeginRelationalTransactionAsync();

        assignment.Parcel.Status = ParcelStatus.Exception;
        assignment.Parcel.UpdatedAtUtc = DateTime.UtcNow;
        if (route.Status == RouteStatus.Planned)
        {
            route.Status = RouteStatus.InProgress;
        }
        route.UpdatedAt = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync();

        var (actorUserId, actorRole, actorDisplayName) = ResolveAuthenticatedActor(request.ActorDisplayName);

        var alertResult = await _alerts.CreateAlertAsync(new CreateAlertRequest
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
            ActorRole = actorRole,
            ActorUserId = actorUserId,
            ActorDisplayName = actorDisplayName
        });

        if (!alertResult.Succeeded)
        {
            if (transaction is not null)
                await transaction.RollbackAsync();
            return StatusCode(alertResult.StatusCode, new ProblemDetails
            {
                Status = alertResult.StatusCode,
                Title = alertResult.ErrorTitle ?? "Could not create delivery exception alert",
                Detail = alertResult.ErrorDetail
            });
        }

        if (transaction is not null)
            await transaction.CommitAsync();

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "ParcelDeliveryException",
                "Parcel",
                assignment.Parcel.Id,
                $"Delivery exception reported for parcel {assignment.Parcel.TrackingNumber} on route {route.RouteCode}.",
                DateTime.UtcNow));
        }

        if (alertResult.StatusCode == StatusCodes.Status201Created)
            return Created($"/api/alerts/{alertResult.Data!.Id}", alertResult.Data);

        return Ok(alertResult.Data);
    }

    // POST /api/routes/reconcile
    // Safely and idempotently reconciles existing routes whose stops are already Completed/Arrived
    // so that completed-stop parcels are Delivered and parent route status matches its stops.
    [HttpPost("reconcile")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<object>> Reconcile()
    {
        await using var transaction = await BeginRelationalTransactionAsync();

        var routesToCheck = await _db.Routes
            .Include(r => r.Truck)
            .Include(r => r.Stops)
                .ThenInclude(s => s.StopParcels)
                    .ThenInclude(sp => sp.Parcel)
            .Where(r => r.Stops.Any(s => s.Status == RouteStopStatus.Completed || s.Status == RouteStopStatus.Arrived))
            .ToListAsync();

        var updatedRouteCodes = new List<string>();
        var affectedTruckCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Guid? firstUpdatedRouteId = null;
        var parcelsUpdated = 0;

        foreach (var route in routesToCheck)
        {
            var routeChanged = false;
            var routeDeliveredAny = false;

            foreach (var stop in route.Stops.OrderBy(s => s.SequenceNumber))
            {
                if (stop.Status is RouteStopStatus.Pending or RouteStopStatus.Arrived)
                {
                    // Enforce sequential delivery order: do not reconcile later Completed stops past an unfinished preceding stop.
                    break;
                }

                if (stop.Status != RouteStopStatus.Completed)
                    continue;

                foreach (var sp in stop.StopParcels)
                {
                    if (sp.Parcel.Status != ParcelStatus.Delivered &&
                        sp.Parcel.Status != ParcelStatus.Exception)
                    {
                        sp.Parcel.Status = ParcelStatus.Delivered;
                        sp.Parcel.UpdatedAtUtc = DateTime.UtcNow;
                        parcelsUpdated++;
                        routeChanged = true;
                        routeDeliveredAny = true;
                    }
                }
            }

            if (routeDeliveredAny && route.Truck is not null && !string.IsNullOrWhiteSpace(route.Truck.TruckCode))
            {
                affectedTruckCodes.Add(route.Truck.TruckCode);
            }

            if (IsActiveRouteStatus(route.Status) && route.Stops.Count > 0)
            {
                var allFinished = route.Stops.All(s => s.Status is RouteStopStatus.Completed or RouteStopStatus.Skipped);
                var anyCompleted = route.Stops.Any(s => s.Status == RouteStopStatus.Completed);
                var anyStarted = route.Stops.Any(s => s.Status is RouteStopStatus.Arrived or RouteStopStatus.Completed);

                if (allFinished && anyCompleted && route.Status != RouteStatus.Completed)
                {
                    route.Status = RouteStatus.Completed;
                    route.UpdatedAt = DateTimeOffset.UtcNow;
                    routeChanged = true;
                }
                else if (route.Status == RouteStatus.Planned && anyStarted)
                {
                    route.Status = RouteStatus.InProgress;
                    route.UpdatedAt = DateTimeOffset.UtcNow;
                    routeChanged = true;
                }
            }

            if (routeChanged)
            {
                firstUpdatedRouteId ??= route.Id;
                updatedRouteCodes.Add(route.RouteCode);
            }
        }

        if (updatedRouteCodes.Count > 0 || parcelsUpdated > 0)
        {
            await _db.SaveChangesAsync();
            foreach (var truckCode in affectedTruckCodes)
            {
                await _alerts.SyncTruckCapacityAlertAsync(truckCode);
            }
        }
        if (transaction is not null)
            await transaction.CommitAsync();

        if (_notifications is not null && (updatedRouteCodes.Count > 0 || parcelsUpdated > 0))
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "RoutesReconciled",
                "Route",
                firstUpdatedRouteId ?? Guid.Empty,
                $"Reconciled {updatedRouteCodes.Count} route(s) and {parcelsUpdated} parcel(s).",
                DateTime.UtcNow));
        }

        return Ok(new
        {
            routesUpdated = updatedRouteCodes.Count,
            parcelsUpdated,
            updatedRouteCodes
        });
    }

    // ----- helpers -----

    private static bool IsActiveRouteStatus(RouteStatus status) =>
        status is RouteStatus.Planned or RouteStatus.InProgress;

    private Task<bool> RouteCodeExists(string code, Guid? ignoreId) =>
        _db.Routes.AnyAsync(r => r.RouteCode == code && r.Id != ignoreId);

    private Task<bool> SequenceExists(Guid routeId, int sequenceNumber, Guid? ignoreStopId) =>
        _db.RouteStops.AnyAsync(s => s.RouteId == routeId &&
                                     s.SequenceNumber == sequenceNumber &&
                                     s.Id != ignoreStopId);

    private Task<decimal> GetRouteAssignedWeight(Guid routeId) =>
        _db.RouteStopParcels
            .Where(sp => sp.RouteStop.RouteId == routeId && sp.Parcel.Status != ParcelStatus.Delivered)
            .SumAsync(sp => sp.Parcel.Weight);

    private async Task<(ActionResult? Error, Truck? Truck)> ValidateTruckForRoute(
        Guid truckId, RouteStatus targetStatus, Guid? ignoreRouteId, decimal currentRouteWeight)
    {
        var truck = await _db.Trucks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == truckId);
        if (truck is null)
        {
            ModelState.AddModelError("TruckId",
                $"Truck '{truckId}' does not exist. Create the truck first.");
            return (ValidationProblem(ModelState), null);
        }

        if (IsActiveRouteStatus(targetStatus))
        {
            if (truck.Status == TruckStatus.Maintenance)
            {
                return (ConflictProblem("Truck in maintenance",
                    $"Truck '{truck.TruckCode}' is currently in Maintenance and cannot be assigned to an active route."), null);
            }

            var conflictingRouteCode = await _db.Routes
                .AsNoTracking()
                .Where(r => r.TruckId == truckId &&
                            r.Id != ignoreRouteId &&
                            (r.Status == RouteStatus.Planned || r.Status == RouteStatus.InProgress))
                .Select(r => r.RouteCode)
                .FirstOrDefaultAsync();

            if (conflictingRouteCode is not null)
            {
                return (ConflictProblem("Truck already assigned to an active route",
                    $"Truck '{truck.TruckCode}' is already assigned to active route '{conflictingRouteCode}'."), null);
            }
        }

        if (currentRouteWeight > truck.MaxWeightCapacity)
        {
            return (ConflictProblem("Truck capacity exceeded",
                $"This route carries {currentRouteWeight} kg of assigned parcels, which exceeds truck " +
                $"'{truck.TruckCode}' capacity ({truck.MaxWeightCapacity} kg)."), null);
        }

        return (null, truck);
    }

    private ActionResult? ValidateRouteStatusTransition(RouteStatus current, RouteStatus next)
    {
        if (current == next) return null;

        var allowed = (current, next) switch
        {
            (RouteStatus.Planned, RouteStatus.InProgress) => true,
            (RouteStatus.Planned, RouteStatus.Cancelled) => true,
            (RouteStatus.InProgress, RouteStatus.Completed) => true,
            (RouteStatus.InProgress, RouteStatus.Cancelled) => true,
            _ => false
        };

        if (allowed) return null;

        return ConflictProblem("Invalid route status transition",
            $"Cannot change route status from {current} to {next}.");
    }

    private ActionResult? ValidateStopStatusTransition(RouteStopStatus current, RouteStopStatus next)
    {
        if (current == next) return null;

        var allowed = (current, next) switch
        {
            (RouteStopStatus.Pending, RouteStopStatus.Arrived) => true,
            (RouteStopStatus.Pending, RouteStopStatus.Completed) => true,
            (RouteStopStatus.Pending, RouteStopStatus.Skipped) => true,
            (RouteStopStatus.Arrived, RouteStopStatus.Completed) => true,
            (RouteStopStatus.Arrived, RouteStopStatus.Skipped) => true,
            _ => false
        };

        if (allowed) return null;

        return ConflictProblem("Invalid stop status transition",
            $"Cannot change stop status from {current} to {next}.");
    }

    private static IQueryable<RouteSummaryResponse> ToSummaryResponses(IQueryable<RouteEntity> routes)
    {
        return routes.Select(r => new RouteSummaryResponse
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
            StopCount = r.Stops.Count(),
            ParcelCount = r.Stops.SelectMany(s => s.StopParcels).Count(),
            AssignedWeight = r.Stops
                .SelectMany(s => s.StopParcels)
                .Where(sp => sp.Parcel.Status != ParcelStatus.Delivered)
                .Sum(sp => sp.Parcel.Weight)
        });
    }

    private Task<RouteDetailResponse?> GetDetailResponse(Guid routeId)
    {
        return _db.Routes
            .AsNoTracking()
            .Where(r => r.Id == routeId)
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
                StopCount = r.Stops.Count(),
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
                        ParcelCount = s.StopParcels.Count(),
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
            .FirstOrDefaultAsync();
    }

    private Task<RouteStopResponse?> GetStopResponse(Guid stopId)
    {
        return _db.RouteStops
            .AsNoTracking()
            .Where(s => s.Id == stopId)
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
                ParcelCount = s.StopParcels.Count(),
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
            .FirstOrDefaultAsync();
    }

    private async Task<IDbContextTransaction?> BeginRelationalTransactionAsync()
    {
        if (!_db.Database.IsRelational() || _db.Database.CurrentTransaction is not null)
            return null;

        return await _db.Database.BeginTransactionAsync();
    }

    private async Task LockTruckRowAsync(Guid truckId)
    {
        if (!_db.Database.IsRelational())
            return;

        await _db.Database.ExecuteSqlRawAsync(
            "SELECT 1 FROM trucks WHERE \"Id\" = {0} FOR UPDATE",
            truckId);
    }

    private async Task LockTruckRowsAsync(IEnumerable<Guid> truckIds)
    {
        if (!_db.Database.IsRelational())
            return;

        // Lock in deterministic order to avoid deadlocks when a route switches trucks.
        foreach (var id in truckIds.Distinct().OrderBy(id => id))
        {
            await _db.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM trucks WHERE \"Id\" = {0} FOR UPDATE",
                id);
        }
    }

    private ActionResult ConflictProblem(string title, string detail) =>
        Conflict(new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = title,
            Detail = detail
        });

    private static ProblemDetails RouteNotFoundProblem(Guid id) => new()
    {
        Status = StatusCodes.Status404NotFound,
        Title = "Route not found",
        Detail = $"No route exists with id '{id}'."
    };

    private static ProblemDetails StopNotFoundProblem(Guid routeId, Guid stopId) => new()
    {
        Status = StatusCodes.Status404NotFound,
        Title = "Route stop not found",
        Detail = $"No stop with id '{stopId}' exists on route '{routeId}'."
    };

    private (Guid? UserId, UserRole Role, string? DisplayName) ResolveAuthenticatedActor(string? fallbackDisplayName)
    {
        if (User?.Identity?.IsAuthenticated == true)
        {
            var rawUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            Guid? userId = Guid.TryParse(rawUserId, out var parsedId) && parsedId != Guid.Empty
                ? parsedId
                : null;

            var appRoles = User.FindAll(ClaimTypes.Role)
                .Select(c => c.Value)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var effectiveRole = UserRole.OperationsSupervisor;
            if (appRoles.Count == 1 && LoginRoleMapper.TryParseRoleName(appRoles[0], out var appRole))
            {
                OperationsDesignation? designation = null;
                if (appRole == AppRole.OperationsStaff)
                {
                    var rawDesignation = User.FindFirstValue(CubeTwinClaimTypes.Designation);
                    if (Enum.TryParse<OperationsDesignation>(rawDesignation, ignoreCase: false, out var parsedDesig)
                        && Enum.IsDefined(parsedDesig))
                    {
                        designation = parsedDesig;
                    }
                }

                if (appRole != AppRole.OperationsStaff || designation.HasValue)
                {
                    effectiveRole = LoginRoleMapper.ToUserRole(appRole, designation);
                }
            }

            var displayName = User.FindFirstValue(ClaimTypes.Email)
                ?? User.FindFirstValue(ClaimTypes.Name);

            return (userId, effectiveRole, displayName);
        }

        var trimmedFallback = string.IsNullOrWhiteSpace(fallbackDisplayName)
            ? null
            : fallbackDisplayName.Trim();
        return (null, UserRole.OperationsSupervisor, trimmedFallback);
    }
}
