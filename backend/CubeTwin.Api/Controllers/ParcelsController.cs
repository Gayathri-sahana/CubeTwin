using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = AuthPolicies.OperationsStaffOrAdmin)]
public class ParcelsController : ControllerBase
{
    private readonly CubeTwinDbContext _db;
    private readonly IAlertService? _alerts;
    private readonly IControlTowerNotificationService? _notifications;
    private readonly ILogger<ParcelsController>? _logger;

    public ParcelsController(
        CubeTwinDbContext db,
        IControlTowerNotificationService? notifications = null,
        IAlertService? alerts = null,
        ILogger<ParcelsController>? logger = null)
    {
        _db = db;
        _notifications = notifications;
        _alerts = alerts;
        _logger = logger;
    }

    // GET /api/parcels
    [HttpGet]
    public async Task<ActionResult<List<ParcelResponse>>> GetAll()
    {
        var parcels = await _db.Parcels
            .AsNoTracking()
            .OrderBy(p => p.DeliverySequence)
            .ToListAsync();

        var parcelIds = parcels.Select(p => p.Id).ToList();
        var routeLinks = parcelIds.Count == 0
            ? new Dictionary<Guid, (Guid RouteId, string RouteCode, string RouteName, Guid StopId, int StopSeq, string StopName)>()
            : (await _db.RouteStopParcels
                    .AsNoTracking()
                    .Where(sp => parcelIds.Contains(sp.ParcelId))
                    .Select(sp => new
                    {
                        sp.ParcelId,
                        sp.AssignedAt,
                        RouteId = sp.RouteStop.Route.Id,
                        RouteCode = sp.RouteStop.Route.RouteCode,
                        RouteName = sp.RouteStop.Route.RouteName,
                        RouteStatus = sp.RouteStop.Route.Status,
                        StopId = sp.RouteStopId,
                        StopSeq = sp.RouteStop.SequenceNumber,
                        StopName = sp.RouteStop.StopName
                    })
                    .ToListAsync())
                .GroupBy(x => x.ParcelId)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var best = g
                            .OrderByDescending(x => x.RouteStatus == RouteStatus.Planned || x.RouteStatus == RouteStatus.InProgress)
                            .ThenByDescending(x => x.AssignedAt)
                            .First();
                        return (best.RouteId, best.RouteCode, best.RouteName, best.StopId, best.StopSeq, best.StopName);
                    });

        return parcels.Select(p =>
        {
            var resp = ParcelResponse.FromParcel(p);
            if (routeLinks.TryGetValue(p.Id, out var link))
            {
                resp.RouteId = link.RouteId;
                resp.RouteCode = link.RouteCode;
                resp.RouteName = link.RouteName;
                resp.RouteStopId = link.StopId;
                resp.RouteStopSequence = link.StopSeq;
                resp.RouteStopName = link.StopName;
            }
            return resp;
        }).ToList();
    }

    // GET /api/parcels/{id}
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ParcelResponse>> GetById(Guid id)
    {
        var parcel = await _db.Parcels.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        if (parcel is null) return NotFound(NotFoundProblem(id));

        var resp = ParcelResponse.FromParcel(parcel);
        var link = await _db.RouteStopParcels
            .AsNoTracking()
            .Where(sp => sp.ParcelId == id)
            .Select(sp => new
            {
                sp.AssignedAt,
                RouteId = sp.RouteStop.Route.Id,
                RouteCode = sp.RouteStop.Route.RouteCode,
                RouteName = sp.RouteStop.Route.RouteName,
                RouteStatus = sp.RouteStop.Route.Status,
                StopId = sp.RouteStopId,
                StopSeq = sp.RouteStop.SequenceNumber,
                StopName = sp.RouteStop.StopName
            })
            .OrderByDescending(x => x.RouteStatus == RouteStatus.Planned || x.RouteStatus == RouteStatus.InProgress)
            .ThenByDescending(x => x.AssignedAt)
            .FirstOrDefaultAsync();

        if (link is not null)
        {
            resp.RouteId = link.RouteId;
            resp.RouteCode = link.RouteCode;
            resp.RouteName = link.RouteName;
            resp.RouteStopId = link.StopId;
            resp.RouteStopSequence = link.StopSeq;
            resp.RouteStopName = link.StopName;
        }

        return resp;
    }

    private async Task<ParcelResponse> BuildParcelResponseAsync(Parcel parcel)
    {
        var resp = ParcelResponse.FromParcel(parcel);
        var link = await _db.RouteStopParcels
            .AsNoTracking()
            .Where(sp => sp.ParcelId == parcel.Id)
            .Select(sp => new
            {
                sp.AssignedAt,
                RouteId = sp.RouteStop.Route.Id,
                RouteCode = sp.RouteStop.Route.RouteCode,
                RouteName = sp.RouteStop.Route.RouteName,
                RouteStatus = sp.RouteStop.Route.Status,
                StopId = sp.RouteStopId,
                StopSeq = sp.RouteStop.SequenceNumber,
                StopName = sp.RouteStop.StopName
            })
            .OrderByDescending(x => x.RouteStatus == RouteStatus.Planned || x.RouteStatus == RouteStatus.InProgress)
            .ThenByDescending(x => x.AssignedAt)
            .FirstOrDefaultAsync();

        if (link is not null)
        {
            resp.RouteId = link.RouteId;
            resp.RouteCode = link.RouteCode;
            resp.RouteName = link.RouteName;
            resp.RouteStopId = link.StopId;
            resp.RouteStopSequence = link.StopSeq;
            resp.RouteStopName = link.StopName;
        }

        return resp;
    }

    // POST /api/parcels
    [HttpPost]
    [ValidateCsrf]
    public async Task<ActionResult<ParcelResponse>> Create(CreateParcelRequest request)
    {
        var invalid = CheckStatus(request);
        if (invalid is not null) return invalid;

        var trackingNumber = request.TrackingNumber.Trim();
        if (await TrackingNumberExists(trackingNumber, null))
            return DuplicateTrackingNumber(trackingNumber);

        var requestedTruckCode = string.IsNullOrWhiteSpace(request.TruckId)
            ? null
            : request.TruckId.Trim().ToUpperInvariant();
        if (requestedTruckCode is null && request.RouteId.HasValue)
        {
            requestedTruckCode = await _db.Routes
                .AsNoTracking()
                .Where(r => r.Id == request.RouteId.Value)
                .Select(r => r.Truck.TruckCode)
                .FirstOrDefaultAsync();
        }

        try
        {
            await using var transaction = (requestedTruckCode is not null || _alerts is not null || request.RouteId.HasValue) && _db.Database.IsRelational()
                ? await _db.Database.BeginTransactionAsync()
                : null;

            try
            {
                if (requestedTruckCode is not null && _db.Database.IsRelational())
                {
                    await _db.Database.ExecuteSqlRawAsync(
                        "SELECT 1 FROM trucks WHERE \"TruckCode\" = {0} FOR UPDATE",
                        requestedTruckCode);
                }

                var (truckError, truckCode) = await CheckTruck(request, null);
                if (truckError is not null)
                {
                    if (transaction is not null) await transaction.RollbackAsync();
                    return truckError;
                }

                var parcel = new Parcel { Id = Guid.NewGuid() };
                CopyValues(request, parcel);
                parcel.TruckId = truckCode;

                var (routeError, updatedTruckCode) = await ApplyRouteStopAssignmentAsync(
                    parcel, request, truckCode, isCreate: true);
                if (routeError is not null)
                {
                    if (transaction is not null) await transaction.RollbackAsync();
                    return routeError;
                }
                truckCode = updatedTruckCode;
                parcel.TruckId = truckCode;

                var needsIncompleteAlert = _alerts is not null && IsMissingOperationalTruckAssignment(parcel);
                var needsCapacitySync = _alerts is not null && !string.IsNullOrWhiteSpace(truckCode);

                _db.Parcels.Add(parcel);
                await _db.SaveChangesAsync();
                if (needsIncompleteAlert)
                {
                    await RaiseIncompleteParcelAlertAsync(parcel);
                }
                if (needsCapacitySync)
                {
                    await _alerts!.SyncTruckCapacityAlertAsync(truckCode!);
                }
                if (transaction is not null)
                    await transaction.CommitAsync();

                if (_notifications is not null)
                {
                    await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                        "ParcelCreated",
                        "Parcel",
                        parcel.Id,
                        $"Parcel {parcel.TrackingNumber} registered.",
                        DateTime.UtcNow));
                }

                return CreatedAtAction(nameof(GetById), new { id = parcel.Id }, await BuildParcelResponseAsync(parcel));
            }
            catch
            {
                if (transaction is not null)
                    await transaction.RollbackAsync();
                throw;
            }
        }
        catch (DbUpdateException ex)
        {
            // Another request may have saved the same tracking number at the same time.
            if (IsTrackingNumberUniqueViolation(ex) || await TrackingNumberExists(trackingNumber, null))
                return DuplicateTrackingNumber(trackingNumber);

            await TryRaiseTechnicalProcessingFailureAsync(null, trackingNumber,
                $"Unexpected database error while creating parcel '{trackingNumber}'.");
            throw;
        }
    }

    // PUT /api/parcels/{id}
    [HttpPut("{id:guid}")]
    [ValidateCsrf]
    public async Task<ActionResult<ParcelResponse>> Update(Guid id, UpdateParcelRequest request)
    {
        var invalid = CheckStatus(request);
        if (invalid is not null) return invalid;

        var parcel = await _db.Parcels.FirstOrDefaultAsync(p => p.Id == id);
        if (parcel is null) return NotFound(NotFoundProblem(id));

        var trackingNumber = request.TrackingNumber.Trim();
        if (await TrackingNumberExists(trackingNumber, id))
            return DuplicateTrackingNumber(trackingNumber);

        var requestedTruckCode = string.IsNullOrWhiteSpace(request.TruckId)
            ? null
            : request.TruckId.Trim().ToUpperInvariant();
        var previousTruckCode = parcel.TruckId;
        var previousStatus = parcel.Status;

        try
        {
            await using var transaction = _db.Database.IsRelational()
                ? await _db.Database.BeginTransactionAsync()
                : null;

            try
            {
                if (_db.Database.IsRelational())
                {
                    var lockCodes = new[] { previousTruckCode?.Trim().ToUpperInvariant(), requestedTruckCode }
                        .Where(c => !string.IsNullOrWhiteSpace(c))
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(c => c, StringComparer.Ordinal);

                    foreach (var lockCode in lockCodes)
                    {
                        await _db.Database.ExecuteSqlRawAsync(
                            "SELECT 1 FROM trucks WHERE \"TruckCode\" = {0} FOR UPDATE",
                            lockCode!);
                    }
                }

                var (truckError, truckCode) = await CheckTruck(request, id);
                if (truckError is not null)
                {
                    if (transaction is not null) await transaction.RollbackAsync();
                    return truckError;
                }

                var truckChanged = !string.Equals(truckCode, parcel.TruckId, StringComparison.OrdinalIgnoreCase);
                var managingRouteInline = request.SyncRouteAssignment || request.RouteId.HasValue || request.RouteStopId.HasValue;

                var activeStop = await _db.RouteStopParcels
                    .AsNoTracking()
                    .Where(sp => sp.ParcelId == id &&
                                 (sp.RouteStop.Route.Status == RouteStatus.Planned ||
                                  sp.RouteStop.Route.Status == RouteStatus.InProgress) &&
                                 (sp.RouteStop.Status == RouteStopStatus.Pending ||
                                  sp.RouteStop.Status == RouteStopStatus.Arrived))
                    .Select(sp => new
                    {
                        RouteCode = sp.RouteStop.Route.RouteCode,
                        StopName = sp.RouteStop.StopName
                    })
                    .FirstOrDefaultAsync();

                if (activeStop is not null)
                {
                    if (request.Status == ParcelStatus.Delivered)
                    {
                        if (transaction is not null) await transaction.RollbackAsync();
                        return Conflict(new ProblemDetails
                        {
                            Status = StatusCodes.Status409Conflict,
                            Title = "Parcel is on an active route stop",
                            Detail = $"Parcel '{parcel.TrackingNumber}' is assigned to active stop '{activeStop.StopName}' " +
                                     $"on route '{activeStop.RouteCode}'. Complete the route stop instead of marking it Delivered manually."
                        });
                    }

                    if (truckChanged && !managingRouteInline)
                    {
                        if (transaction is not null) await transaction.RollbackAsync();
                        return Conflict(new ProblemDetails
                        {
                            Status = StatusCodes.Status409Conflict,
                            Title = "Parcel is on an active route stop",
                            Detail = $"Parcel '{parcel.TrackingNumber}' is assigned to active stop '{activeStop.StopName}' " +
                                     $"on route '{activeStop.RouteCode}'. Remove it from the route stop before changing its truck assignment."
                        });
                    }
                }

                if (parcel.Status == ParcelStatus.Delivered)
                {
                    var completedStop = await _db.RouteStopParcels
                        .AsNoTracking()
                        .Where(sp => sp.ParcelId == id && sp.RouteStop.Status == RouteStopStatus.Completed)
                        .Select(sp => new
                        {
                            RouteCode = sp.RouteStop.Route.RouteCode,
                            StopName = sp.RouteStop.StopName
                        })
                        .FirstOrDefaultAsync();

                    if (completedStop is not null)
                    {
                        if (request.Status != ParcelStatus.Delivered)
                        {
                            if (transaction is not null) await transaction.RollbackAsync();
                            return Conflict(new ProblemDetails
                            {
                                Status = StatusCodes.Status409Conflict,
                                Title = "Delivered parcel cannot be reverted",
                                Detail = $"Parcel '{parcel.TrackingNumber}' was delivered on completed stop '{completedStop.StopName}' " +
                                         $"(route '{completedStop.RouteCode}') and its status cannot be reverted."
                            });
                        }

                        if (truckChanged)
                        {
                            if (transaction is not null) await transaction.RollbackAsync();
                            return Conflict(new ProblemDetails
                            {
                                Status = StatusCodes.Status409Conflict,
                                Title = "Delivered parcel truck cannot be changed",
                                Detail = $"Parcel '{parcel.TrackingNumber}' was delivered on completed stop '{completedStop.StopName}' " +
                                         $"(route '{completedStop.RouteCode}') and its truck assignment cannot be changed."
                            });
                        }
                    }
                }

                var physicalOrPackingChanged =
                    parcel.Length != request.LengthM ||
                    parcel.Width != request.WidthM ||
                    parcel.Height != request.HeightM ||
                    parcel.Weight != request.WeightKg ||
                    parcel.Fragile != request.Fragile ||
                    parcel.DeliverySequence != request.DeliverySequence;
                var statusRegressedToPreLoading =
                    request.Status is ParcelStatus.Received or ParcelStatus.Sorted;

                if (truckChanged || physicalOrPackingChanged || statusRegressedToPreLoading)
                {
                    var confirmedPlanCode = await _db.LoadingPlanItems
                        .AsNoTracking()
                        .Where(i =>
                            i.IsPlaced &&
                            i.ParcelId == id &&
                            (i.LoadingPlan!.Status == LoadingPlanStatus.Confirmed ||
                             i.LoadingPlan.Status == LoadingPlanStatus.Dispatched))
                        .Select(i => i.LoadingPlan!.PlanCode)
                        .FirstOrDefaultAsync();

                    if (confirmedPlanCode is not null)
                    {
                        if (transaction is not null) await transaction.RollbackAsync();

                        var reason = truckChanged
                            ? "cannot change its truck assignment"
                            : physicalOrPackingChanged
                                ? "cannot change its dimensions, weight, fragility, or delivery sequence"
                                : $"cannot revert its status to {request.Status}";

                        return Conflict(new ProblemDetails
                        {
                            Status = StatusCodes.Status409Conflict,
                            Title = "Parcel is locked in a confirmed loading plan",
                            Detail = $"Parcel '{parcel.TrackingNumber}' is placed in loading plan '{confirmedPlanCode}' and {reason}."
                        });
                    }
                }

                CopyValues(request, parcel);
                parcel.TruckId = truckCode;

                var (routeError, updatedTruckCode) = await ApplyRouteStopAssignmentAsync(
                    parcel, request, truckCode, isCreate: false);
                if (routeError is not null)
                {
                    if (transaction is not null) await transaction.RollbackAsync();
                    return routeError;
                }
                truckCode = updatedTruckCode;
                parcel.TruckId = truckCode;

                var needsIncompleteAlert = _alerts is not null && IsMissingOperationalTruckAssignment(parcel);
                var needsIncompleteResolve = _alerts is not null && !needsIncompleteAlert;

                await _db.SaveChangesAsync();
                if (needsIncompleteAlert)
                {
                    await RaiseIncompleteParcelAlertAsync(parcel);
                }
                else if (needsIncompleteResolve)
                {
                    var resolutionNote = !string.IsNullOrWhiteSpace(parcel.TruckId)
                        ? $"Parcel '{parcel.TrackingNumber}' was assigned to truck '{parcel.TruckId}'."
                        : $"Parcel '{parcel.TrackingNumber}' status changed to {parcel.Status}.";
                    await _alerts!.ResolveActiveAlertByDedupeKeyAsync(
                        $"IncompleteParcelInformation:{parcel.Id:D}",
                        resolutionNote);
                }
                if (_alerts is not null && !string.IsNullOrWhiteSpace(truckCode))
                {
                    await _alerts.SyncTruckCapacityAlertAsync(truckCode);
                }
                if (_alerts is not null && !string.IsNullOrWhiteSpace(previousTruckCode) &&
                    !string.Equals(previousTruckCode, truckCode, StringComparison.OrdinalIgnoreCase))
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
        }
        catch (DbUpdateException ex)
        {
            if (IsTrackingNumberUniqueViolation(ex) || await TrackingNumberExists(trackingNumber, id))
                return DuplicateTrackingNumber(trackingNumber);

            await TryRaiseTechnicalProcessingFailureAsync(parcel.Id, trackingNumber,
                $"Unexpected database error while updating parcel '{trackingNumber}'.");
            throw;
        }

        if (_notifications is not null)
        {
            var eventType = previousStatus != parcel.Status ? "ParcelStatusChanged" : "ParcelUpdated";
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                eventType,
                "Parcel",
                parcel.Id,
                $"Parcel {parcel.TrackingNumber} updated (status: {parcel.Status}).",
                DateTime.UtcNow));
        }

        return await BuildParcelResponseAsync(parcel);
    }

    // DELETE /api/parcels/{id}
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<IActionResult> Delete(Guid id)
    {
        var parcel = await _db.Parcels.FirstOrDefaultAsync(p => p.Id == id);
        if (parcel is null) return NotFound(NotFoundProblem(id));

        if (parcel.Status == ParcelStatus.Delivered)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Parcel cannot be deleted",
                Detail = $"Parcel '{parcel.TrackingNumber}' has been Delivered and cannot be deleted. Delivered parcels are retained permanently for operational and delivery history."
            });
        }

        var routeStopCount = await _db.RouteStopParcels.CountAsync(sp => sp.ParcelId == id);
        if (routeStopCount > 0)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Parcel is referenced by route stops",
                Detail = $"Parcel '{parcel.TrackingNumber}' is referenced by {routeStopCount} route stop assignment(s) and cannot be deleted."
            });
        }

        var referencingPlanCodes = await _db.LoadingPlanItems
            .AsNoTracking()
            .Where(i => i.ParcelId == id)
            .Select(i => i.LoadingPlan != null ? i.LoadingPlan.PlanCode : i.LoadingPlanId.ToString())
            .Distinct()
            .OrderBy(code => code)
            .ToListAsync();

        if (referencingPlanCodes.Count > 0)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Parcel is referenced by loading plans",
                Detail = $"Parcel '{parcel.TrackingNumber}' is referenced by loading plan(s) {string.Join(", ", referencingPlanCodes)} and cannot be deleted."
            });
        }

        if (parcel.Status != ParcelStatus.Received)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Parcel cannot be deleted",
                Detail = $"Parcel '{parcel.TrackingNumber}' has status {parcel.Status} and cannot be deleted. Only unassigned Received parcels can be deleted."
            });
        }

        var previousTruckCode = parcel.TruckId;
        var needsCapacitySync = _alerts is not null && !string.IsNullOrWhiteSpace(previousTruckCode);
        await using var transaction = needsCapacitySync && _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync()
            : null;

        _db.Parcels.Remove(parcel);
        try
        {
            await _db.SaveChangesAsync();
            if (needsCapacitySync)
            {
                await _alerts!.SyncTruckCapacityAlertAsync(previousTruckCode!);
            }
            if (transaction is not null)
                await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            if (transaction is not null)
                await transaction.RollbackAsync();

            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Parcel is in use",
                Detail = $"Parcel '{parcel.TrackingNumber}' cannot be deleted because it is referenced by existing operational records (routes or loading plans)."
            });
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "ParcelDeleted",
                "Parcel",
                parcel.Id,
                $"Parcel {parcel.TrackingNumber} deleted.",
                DateTime.UtcNow));
        }
        return NoContent();
    }

    // ----- helpers -----

    // Checks the truck assignment. Returns the truck's exact code (or null if unassigned),
    // or an error when the truck does not exist or would be overloaded.
    private async Task<(ActionResult? Error, string? TruckCode)> CheckTruck(
        CreateParcelRequest request, Guid? ignoreParcelId)
    {
        if (string.IsNullOrWhiteSpace(request.TruckId)) return (null, null);

        var code = request.TruckId.Trim().ToUpperInvariant();
        var truck = await _db.Trucks.AsNoTracking().FirstOrDefaultAsync(t => t.TruckCode == code);
        if (truck is null)
        {
            ModelState.AddModelError(nameof(request.TruckId),
                $"Truck '{request.TruckId.Trim()}' does not exist. Create the truck first or leave the parcel unassigned.");
            return (ValidationProblem(ModelState), null);
        }

        // Delivered parcels retain their historical truck assignment but do not consume active capacity.
        if (request.Status == ParcelStatus.Delivered)
            return (null, truck.TruckCode);

        if (truck.Status == TruckStatus.Maintenance)
        {
            return (Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Truck in maintenance",
                Detail = $"Truck '{truck.TruckCode}' is currently in Maintenance and cannot be assigned active parcels."
            }), null);
        }

        // Active (non-Delivered) weight already on the truck, not counting this parcel (when it is being updated).
        var assignedWeight = await _db.Parcels
            .Where(p => p.TruckId == truck.TruckCode && p.Id != ignoreParcelId && p.Status != ParcelStatus.Delivered)
            .SumAsync(p => p.Weight);

        if (assignedWeight + request.WeightKg > truck.MaxWeightCapacity)
        {
            var remaining = Math.Max(0, truck.MaxWeightCapacity - assignedWeight);
            return (Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Truck capacity exceeded",
                Detail = $"Truck '{truck.TruckCode}' has {remaining} kg of capacity left " +
                         $"(max {truck.MaxWeightCapacity} kg), but this parcel weighs {request.WeightKg} kg."
            }), null);
        }

        return (null, truck.TruckCode);
    }

    private Task<bool> TrackingNumberExists(string trackingNumber, Guid? ignoreId)
    {
        var normalized = trackingNumber.Trim().ToLowerInvariant();
        return _db.Parcels.AnyAsync(p => p.TrackingNumber.Trim().ToLower() == normalized && p.Id != ignoreId);
    }

    private static bool IsTrackingNumberUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg &&
        (string.Equals(pg.ConstraintName, "IX_parcels_TrackingNumber", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(pg.ConstraintName, "UX_parcels_TrackingNumber_Normalized", StringComparison.OrdinalIgnoreCase));

    private static void CopyValues(CreateParcelRequest request, Parcel parcel)
    {
        EntityMapper.ApplyToEntity(request, parcel);
    }

    // Rejects values that are not a real status (for example a number like 99).
    private ActionResult? CheckStatus(CreateParcelRequest request)
    {
        if (request.Status is not null && Enum.IsDefined(request.Status.Value))
            return null;

        ModelState.AddModelError(nameof(request.Status),
            "Status must be one of: Received, Sorted, Loading, Loaded, Delivered, Exception.");
        return ValidationProblem(ModelState);
    }

    private ActionResult DuplicateTrackingNumber(string trackingNumber)
    {
        return Conflict(new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "Duplicate tracking number",
            Detail = $"A parcel with tracking number '{trackingNumber}' already exists."
        });
    }

    private static ProblemDetails NotFoundProblem(Guid id) => new()
    {
        Status = StatusCodes.Status404NotFound,
        Title = "Parcel not found",
        Detail = $"No parcel exists with id '{id}'."
    };

    // Operational stage check: Loading/Loaded requires a truck assignment.
    private static bool IsMissingOperationalTruckAssignment(Parcel parcel) =>
        (parcel.Status == ParcelStatus.Loading || parcel.Status == ParcelStatus.Loaded) &&
        string.IsNullOrWhiteSpace(parcel.TruckId);

    private Task RaiseIncompleteParcelAlertAsync(Parcel parcel) =>
        _alerts is null
            ? Task.CompletedTask
            : _alerts.CreateAlertAsync(new CreateAlertRequest
            {
                Category = AlertCategory.Parcel,
                AlertType = AlertType.IncompleteParcelInformation,
                Severity = AlertSeverity.Medium,
                Title = $"Incomplete operational info for parcel {parcel.TrackingNumber}",
                Message = $"Parcel '{parcel.TrackingNumber}' entered {parcel.Status} stage without an assigned truck.",
                DedupeKey = $"IncompleteParcelInformation:{parcel.Id:D}",
                ParcelId = parcel.Id
            });

    private async Task<(ActionResult? Error, string? TruckCode)> ApplyRouteStopAssignmentAsync(
        Parcel parcel,
        CreateParcelRequest request,
        string? resolvedTruckCode,
        bool isCreate)
    {
        var shouldSync = request.SyncRouteAssignment || request.RouteId.HasValue || request.RouteStopId.HasValue;
        if (!shouldSync)
            return (null, resolvedTruckCode);

        if (request.RouteId.HasValue ^ request.RouteStopId.HasValue)
        {
            ModelState.AddModelError(nameof(request.RouteStopId),
                "Both RouteId and RouteStopId must be provided together.");
            return (ValidationProblem(ModelState), resolvedTruckCode);
        }

        // Load any active route-stop assignments for this parcel (only possible on Update).
        var existingActiveAssignments = isCreate
            ? []
            : await _db.RouteStopParcels
                .Include(sp => sp.RouteStop)
                .ThenInclude(s => s.Route)
                .Where(sp =>
                    sp.ParcelId == parcel.Id &&
                    (sp.RouteStop.Route.Status == RouteStatus.Planned ||
                     sp.RouteStop.Route.Status == RouteStatus.InProgress) &&
                    (sp.RouteStop.Status == RouteStopStatus.Pending ||
                     sp.RouteStop.Status == RouteStopStatus.Arrived))
                .ToListAsync();

        // Explicit clear (SyncRouteAssignment = true, RouteId = null, RouteStopId = null)
        if (!request.RouteId.HasValue && !request.RouteStopId.HasValue)
        {
            if (existingActiveAssignments.Count > 0)
            {
                var confirmedPlanCode = await _db.LoadingPlanItems
                    .AsNoTracking()
                    .Where(i =>
                        i.IsPlaced &&
                        i.ParcelId == parcel.Id &&
                        (i.LoadingPlan!.Status == LoadingPlanStatus.Confirmed ||
                         i.LoadingPlan.Status == LoadingPlanStatus.Dispatched))
                    .Select(i => i.LoadingPlan!.PlanCode)
                    .FirstOrDefaultAsync();

                if (confirmedPlanCode is not null)
                {
                    return (Conflict(new ProblemDetails
                    {
                        Status = StatusCodes.Status409Conflict,
                        Title = "Parcel is locked in a confirmed loading plan",
                        Detail = $"Parcel '{parcel.TrackingNumber}' is placed in loading plan '{confirmedPlanCode}' and cannot be unassigned from its route."
                    }), resolvedTruckCode);
                }

                _db.RouteStopParcels.RemoveRange(existingActiveAssignments);
            }
            return (null, resolvedTruckCode);
        }

        var routeId = request.RouteId!.Value;
        var stopId = request.RouteStopId!.Value;

        if (parcel.Status == ParcelStatus.Delivered)
        {
            return (Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Parcel already delivered",
                Detail = $"Parcel '{parcel.TrackingNumber}' is Delivered and cannot be assigned to a route stop."
            }), resolvedTruckCode);
        }

        var route = await _db.Routes
            .Include(r => r.Truck)
            .FirstOrDefaultAsync(r => r.Id == routeId);
        if (route is null)
        {
            ModelState.AddModelError(nameof(request.RouteId), $"Route '{routeId}' does not exist.");
            return (ValidationProblem(ModelState), resolvedTruckCode);
        }

        if (route.Status is not (RouteStatus.Planned or RouteStatus.InProgress))
        {
            return (Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Route is closed",
                Detail = $"Cannot assign parcels to route '{route.RouteCode}' because its status is {route.Status}."
            }), resolvedTruckCode);
        }

        var stop = await _db.RouteStops
            .FirstOrDefaultAsync(s => s.Id == stopId && s.RouteId == routeId);
        if (stop is null)
        {
            ModelState.AddModelError(nameof(request.RouteStopId),
                $"Route stop '{stopId}' does not exist on route '{route.RouteCode}'.");
            return (ValidationProblem(ModelState), resolvedTruckCode);
        }

        if (stop.Status is RouteStopStatus.Completed or RouteStopStatus.Skipped)
        {
            return (Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Stop is closed",
                Detail = $"Cannot assign parcels to stop '{stop.StopName}' because its status is {stop.Status}."
            }), resolvedTruckCode);
        }

        if (!string.IsNullOrWhiteSpace(resolvedTruckCode) &&
            !string.Equals(resolvedTruckCode, route.Truck.TruckCode, StringComparison.OrdinalIgnoreCase))
        {
            return (Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Route truck mismatch",
                Detail = $"Route '{route.RouteCode}' belongs to truck '{route.Truck.TruckCode}', which does not match '{resolvedTruckCode}'."
            }), resolvedTruckCode);
        }

        if (string.IsNullOrWhiteSpace(resolvedTruckCode))
        {
            if (route.Truck.Status == TruckStatus.Maintenance)
            {
                return (Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Truck in maintenance",
                    Detail = $"Truck '{route.Truck.TruckCode}' is currently in Maintenance and cannot be assigned active parcels."
                }), resolvedTruckCode);
            }

            var activeTruckOtherWeight = await _db.Parcels
                .Where(p => p.TruckId == route.Truck.TruckCode && p.Id != parcel.Id && p.Status != ParcelStatus.Delivered)
                .SumAsync(p => p.Weight);

            if (activeTruckOtherWeight + parcel.Weight > route.Truck.MaxWeightCapacity)
            {
                var remaining = Math.Max(0, route.Truck.MaxWeightCapacity - activeTruckOtherWeight);
                return (Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Truck capacity exceeded",
                    Detail = $"Truck '{route.Truck.TruckCode}' has {remaining} kg of capacity left (max {route.Truck.MaxWeightCapacity} kg), but this parcel weighs {parcel.Weight} kg."
                }), resolvedTruckCode);
            }

            resolvedTruckCode = route.Truck.TruckCode;
        }

        // Sync Destination and DeliverySequence from the authoritative route stop.
        parcel.Destination = stop.Destination;
        parcel.DeliverySequence = stop.SequenceNumber;
        parcel.TruckId = route.Truck.TruckCode;

        var alreadyOnTargetStop = existingActiveAssignments.Any(sp => sp.RouteStopId == stopId);
        if (!alreadyOnTargetStop)
        {
            var toRemove = existingActiveAssignments.Where(sp => sp.RouteStopId != stopId).ToList();
            if (toRemove.Count > 0)
            {
                var confirmedPlanCode = await _db.LoadingPlanItems
                    .AsNoTracking()
                    .Where(i =>
                        i.IsPlaced &&
                        i.ParcelId == parcel.Id &&
                        (i.LoadingPlan!.Status == LoadingPlanStatus.Confirmed ||
                         i.LoadingPlan.Status == LoadingPlanStatus.Dispatched))
                    .Select(i => i.LoadingPlan!.PlanCode)
                    .FirstOrDefaultAsync();

                if (confirmedPlanCode is not null)
                {
                    return (Conflict(new ProblemDetails
                    {
                        Status = StatusCodes.Status409Conflict,
                        Title = "Parcel is locked in a confirmed loading plan",
                        Detail = $"Parcel '{parcel.TrackingNumber}' is placed in loading plan '{confirmedPlanCode}' and cannot be reassigned to another stop."
                    }), resolvedTruckCode);
                }

                _db.RouteStopParcels.RemoveRange(toRemove);
            }

            _db.RouteStopParcels.Add(new RouteStopParcel
            {
                Id = Guid.NewGuid(),
                RouteStopId = stopId,
                ParcelId = parcel.Id,
                AssignedAt = DateTimeOffset.UtcNow
            });
            route.UpdatedAt = DateTimeOffset.UtcNow;
        }

        return (null, resolvedTruckCode);
    }

    private async Task TryRaiseTechnicalProcessingFailureAsync(Guid? parcelId, string trackingNumber, string reason)
    {
        if (_alerts is null) return;
        try
        {
            _db.ChangeTracker.Clear();
            await _alerts.RaiseParcelProcessingFailedAsync(parcelId, trackingNumber, reason, isTechnicalFailure: true);
        }
        catch (Exception ex)
        {
            // Never mask the original technical exception if alert persistence also fails,
            // but log the failure for operational visibility.
            _logger?.LogError(ex,
                "Failed to persist technical ParcelProcessingFailed alert for parcel '{TrackingNumber}' ({ParcelId}).",
                trackingNumber, parcelId);
        }
    }
}
