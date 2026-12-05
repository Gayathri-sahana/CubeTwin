using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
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

        return parcels.Select(ParcelResponse.FromParcel).ToList();
    }

    // GET /api/parcels/{id}
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ParcelResponse>> GetById(Guid id)
    {
        var parcel = await _db.Parcels.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        if (parcel is null) return NotFound(NotFoundProblem(id));

        return ParcelResponse.FromParcel(parcel);
    }

    // POST /api/parcels
    [HttpPost]
    public async Task<ActionResult<ParcelResponse>> Create(CreateParcelRequest request)
    {
        var invalid = CheckStatus(request);
        if (invalid is not null) return invalid;

        var trackingNumber = request.TrackingNumber.Trim();
        if (await TrackingNumberExists(trackingNumber, null))
            return DuplicateTrackingNumber(trackingNumber);

        var (truckError, truckCode) = await CheckTruck(request, null);
        if (truckError is not null) return truckError;

        var parcel = new Parcel { Id = Guid.NewGuid() };
        CopyValues(request, parcel);
        parcel.TruckId = truckCode;

        var needsIncompleteAlert = _alerts is not null && IsMissingOperationalTruckAssignment(parcel);
        var needsCapacitySync = _alerts is not null && !string.IsNullOrWhiteSpace(truckCode);

        try
        {
            await using var transaction = (needsIncompleteAlert || needsCapacitySync) && _db.Database.IsRelational()
                ? await _db.Database.BeginTransactionAsync()
                : null;

            _db.Parcels.Add(parcel);
            try
            {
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
            }
            catch
            {
                if (transaction is not null)
                    await transaction.RollbackAsync();
                throw;
            }
        }
        catch (DbUpdateException)
        {
            // Another request may have saved the same tracking number at the same time.
            if (await TrackingNumberExists(trackingNumber, null))
                return DuplicateTrackingNumber(trackingNumber);

            await TryRaiseTechnicalProcessingFailureAsync(null, trackingNumber,
                $"Unexpected database error while creating parcel '{trackingNumber}'.");
            throw;
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "ParcelCreated",
                "Parcel",
                parcel.Id,
                $"Parcel {parcel.TrackingNumber} registered.",
                DateTime.UtcNow));
        }

        return CreatedAtAction(nameof(GetById), new { id = parcel.Id }, ParcelResponse.FromParcel(parcel));
    }

    // PUT /api/parcels/{id}
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ParcelResponse>> Update(Guid id, UpdateParcelRequest request)
    {
        var invalid = CheckStatus(request);
        if (invalid is not null) return invalid;

        var parcel = await _db.Parcels.FirstOrDefaultAsync(p => p.Id == id);
        if (parcel is null) return NotFound(NotFoundProblem(id));

        var trackingNumber = request.TrackingNumber.Trim();
        if (await TrackingNumberExists(trackingNumber, id))
            return DuplicateTrackingNumber(trackingNumber);

        var (truckError, truckCode) = await CheckTruck(request, id);
        if (truckError is not null) return truckError;

        var truckChanged = !string.Equals(truckCode, parcel.TruckId, StringComparison.OrdinalIgnoreCase);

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
                return Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Parcel is on an active route stop",
                    Detail = $"Parcel '{parcel.TrackingNumber}' is assigned to active stop '{activeStop.StopName}' " +
                             $"on route '{activeStop.RouteCode}'. Complete the route stop instead of marking it Delivered manually."
                });
            }

            if (truckChanged)
            {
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

        var previousTruckCode = parcel.TruckId;
        var previousStatus = parcel.Status;
        CopyValues(request, parcel);
        parcel.TruckId = truckCode;

        var needsIncompleteAlert = _alerts is not null && IsMissingOperationalTruckAssignment(parcel);
        var needsIncompleteResolve = _alerts is not null && !needsIncompleteAlert;
        var needsCapacitySync = _alerts is not null && (!string.IsNullOrWhiteSpace(truckCode) || !string.IsNullOrWhiteSpace(previousTruckCode));

        try
        {
            await using var transaction = (needsIncompleteAlert || needsIncompleteResolve || needsCapacitySync) && _db.Database.IsRelational()
                ? await _db.Database.BeginTransactionAsync()
                : null;

            try
            {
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
        catch (DbUpdateException)
        {
            if (await TrackingNumberExists(trackingNumber, id))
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

        return ParcelResponse.FromParcel(parcel);
    }

    // DELETE /api/parcels/{id}
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var parcel = await _db.Parcels.FirstOrDefaultAsync(p => p.Id == id);
        if (parcel is null) return NotFound(NotFoundProblem(id));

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
                Detail = $"Parcel '{parcel.TrackingNumber}' cannot be deleted because it is referenced by existing route records."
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
        var lower = trackingNumber.ToLower();
        return _db.Parcels.AnyAsync(p => p.TrackingNumber.ToLower() == lower && p.Id != ignoreId);
    }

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
