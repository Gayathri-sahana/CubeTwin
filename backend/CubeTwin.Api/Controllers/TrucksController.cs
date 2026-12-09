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
public class TrucksController : ControllerBase
{
    private readonly CubeTwinDbContext _db;
    private readonly IAlertService? _alerts;
    private readonly IControlTowerNotificationService? _notifications;
    private readonly IDriverService? _drivers;

    public TrucksController(
        CubeTwinDbContext db,
        IControlTowerNotificationService? notifications = null,
        IAlertService? alerts = null,
        IDriverService? drivers = null)
    {
        _db = db;
        _notifications = notifications;
        _alerts = alerts;
        _drivers = drivers;
    }

    // GET /api/trucks
    [HttpGet]
    public async Task<ActionResult<List<TruckResponse>>> GetAll()
    {
        return await ToResponsesAsync(_db.Trucks.AsNoTracking().OrderBy(t => t.TruckCode));
    }

    // GET /api/trucks/{id}
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TruckResponse>> GetById(Guid id)
    {
        var trucks = await ToResponsesAsync(_db.Trucks.AsNoTracking().Where(t => t.Id == id));
        var truck = trucks.FirstOrDefault();
        if (truck is null) return NotFound(NotFoundProblem(id));

        return truck;
    }

    // POST /api/trucks
    [HttpPost]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<TruckResponse>> Create(CreateTruckRequest request)
    {
        var invalid = CheckStatus(request);
        if (invalid is not null) return invalid;

        var code = request.TruckCode.Trim().ToUpperInvariant();
        var registration = request.RegistrationNumber.Trim();

        var duplicate = await FindDuplicate(code, registration, null);
        if (duplicate is not null) return duplicate;

        var truck = new Truck { Id = Guid.NewGuid() };
        CopyValues(request, truck);

        _db.Trucks.Add(truck);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Another request may have saved the same code or registration at the same time.
            var raced = await FindDuplicate(code, registration, null);
            if (raced is not null) return raced;
            throw;
        }

        var responses = await ToResponsesAsync(_db.Trucks.AsNoTracking().Where(t => t.Id == truck.Id));

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "TruckCreated",
                "Truck",
                truck.Id,
                $"Truck {truck.TruckCode} created.",
                DateTime.UtcNow));
        }

        return CreatedAtAction(nameof(GetById), new { id = truck.Id }, responses[0]);
    }

    // PUT /api/trucks/{id}
    [HttpPut("{id:guid}")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<TruckResponse>> Update(Guid id, UpdateTruckRequest request)
    {
        var invalid = CheckStatus(request);
        if (invalid is not null) return invalid;

        var truck = await _db.Trucks.FirstOrDefaultAsync(t => t.Id == id);
        if (truck is null) return NotFound(NotFoundProblem(id));

        var code = request.TruckCode.Trim().ToUpperInvariant();
        var registration = request.RegistrationNumber.Trim();

        var duplicate = await FindDuplicate(code, registration, id);
        if (duplicate is not null) return duplicate;

        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync()
            : null;

        if (_db.Database.IsRelational())
        {
            await _db.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM trucks WHERE \"Id\" = {0} FOR UPDATE",
                id);
        }

        var parcels = await _db.Parcels
            .Where(p => p.TruckId == truck.TruckCode)
            .Select(p => new { p.Weight, p.Status })
            .ToListAsync();

        // Parcels reference the truck by its code, so the code is locked while any parcel (including Delivered history) uses it.
        if (code != truck.TruckCode && parcels.Count > 0)
        {
            if (transaction is not null) await transaction.RollbackAsync();
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Truck code cannot be changed",
                Detail = $"Truck '{truck.TruckCode}' has {parcels.Count} assigned parcel(s). " +
                         "Reassign or remove them before changing the truck code."
            });
        }

        // The new capacity must still hold the active (non-Delivered) parcels currently assigned.
        var assignedWeight = parcels
            .Where(p => p.Status != ParcelStatus.Delivered)
            .Sum(p => p.Weight);
        if (request.MaxWeightCapacityKg < assignedWeight)
        {
            if (transaction is not null) await transaction.RollbackAsync();
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Capacity too low",
                Detail = $"Truck '{truck.TruckCode}' already carries {assignedWeight} kg. " +
                         $"Max weight capacity cannot be set below that ({request.MaxWeightCapacityKg} kg requested)."
            });
        }

        // A truck cannot be moved to Maintenance while assigned to an active route.
        if (request.Status == TruckStatus.Maintenance)
        {
            var activeRouteCode = await _db.Routes
                .AsNoTracking()
                .Where(r => r.TruckId == id &&
                            (r.Status == RouteStatus.Planned || r.Status == RouteStatus.InProgress))
                .Select(r => r.RouteCode)
                .FirstOrDefaultAsync();

            if (activeRouteCode is not null)
            {
                if (transaction is not null) await transaction.RollbackAsync();
                return Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Truck has active route",
                    Detail = $"Truck '{truck.TruckCode}' is assigned to active route '{activeRouteCode}' " +
                             "and cannot be moved to Maintenance."
                });
            }
        }

        var capacityChanged = _alerts is not null && request.MaxWeightCapacityKg != truck.MaxWeightCapacity;
        var previousStatus = truck.Status;
        CopyValues(request, truck);
        try
        {
            await _db.SaveChangesAsync();
            if (capacityChanged)
            {
                await _alerts!.SyncTruckCapacityAlertAsync(truck.TruckCode);
            }
            if (transaction is not null)
                await transaction.CommitAsync();
        }
        catch (DbUpdateException)
        {
            if (transaction is not null)
                await transaction.RollbackAsync();

            var raced = await FindDuplicate(code, registration, id);
            if (raced is not null) return raced;
            throw;
        }

        var responses = await ToResponsesAsync(_db.Trucks.AsNoTracking().Where(t => t.Id == id));

        if (_notifications is not null)
        {
            var eventType = previousStatus != truck.Status ? "TruckStatusChanged" : "TruckUpdated";
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                eventType,
                "Truck",
                truck.Id,
                $"Truck {truck.TruckCode} updated (status: {truck.Status}).",
                DateTime.UtcNow));
        }

        return responses[0];
    }

    // GET /api/trucks/{id}/driver
    [HttpGet("{id:guid}/driver")]
    public async Task<ActionResult<TruckAssignedDriverResponse>> GetAssignedDriver(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var driverService = _drivers ?? new DriverService(_db);
        var result = await driverService.GetTruckAssignedDriverAsync(id, cancellationToken);
        if (result is null) return NotFound(NotFoundProblem(id));
        return Ok(result);
    }

    // PUT /api/trucks/{id}/driver
    [HttpPut("{id:guid}/driver")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<ActionResult<TruckAssignedDriverResponse>> SetAssignedDriver(
        Guid id,
        AssignTruckDriverRequest request,
        CancellationToken cancellationToken = default)
    {
        var driverService = _drivers ?? new DriverService(_db);
        var result = await driverService.SetTruckDriverAsync(id, request.DriverId, cancellationToken);
        if (!result.Succeeded)
            return StatusCode(result.Error!.Status ?? StatusCodes.Status400BadRequest, result.Error);

        return Ok(result.Value);
    }

    // DELETE /api/trucks/{id}
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AuthPolicies.SupervisorOrAdmin)]
    [ValidateCsrf]
    public async Task<IActionResult> Delete(Guid id)
    {
        var truck = await _db.Trucks.FirstOrDefaultAsync(t => t.Id == id);
        if (truck is null) return NotFound(NotFoundProblem(id));

        var parcelCount = await _db.Parcels.CountAsync(p => p.TruckId == truck.TruckCode);
        if (parcelCount > 0)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Truck has assigned parcels",
                Detail = $"Truck '{truck.TruckCode}' still has {parcelCount} assigned parcel(s). " +
                         "Unassign or move them before deleting the truck."
            });
        }

        var routeCount = await _db.Routes.CountAsync(r => r.TruckId == id);
        if (routeCount > 0)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Truck is referenced by routes",
                Detail = $"Truck '{truck.TruckCode}' is referenced by {routeCount} route(s) and cannot be deleted."
            });
        }

        _db.Trucks.Remove(truck);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Truck is in use",
                Detail = $"Truck '{truck.TruckCode}' cannot be deleted because it is referenced by existing parcel or route records."
            });
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "TruckDeleted",
                "Truck",
                truck.Id,
                $"Truck {truck.TruckCode} deleted.",
                DateTime.UtcNow));
        }
        return NoContent();
    }

    // ----- helpers -----

    // Adds the calculated fields (parcel count and weight) from the parcels table
    // and maps stored dimensions (m) to the API standard (mm).
    private async Task<List<TruckResponse>> ToResponsesAsync(IQueryable<Truck> trucks)
    {
        var rows = await trucks
            .Select(t => new
            {
                Truck = t,
                ParcelCount = t.Parcels.Count(p => p.Status != ParcelStatus.Delivered),
                AssignedWeight = t.Parcels
                    .Where(p => p.Status != ParcelStatus.Delivered)
                    .Sum(p => p.Weight)
            })
            .ToListAsync();

        var truckIds = rows.Select(r => r.Truck.Id).ToList();
        var activeAssignments = truckIds.Count == 0
            ? new Dictionary<Guid, DriverAssignment>()
            : await _db.DriverAssignments
                .AsNoTracking()
                .Where(a => a.IsActive && truckIds.Contains(a.TruckId))
                .Include(a => a.Driver)
                .ToDictionaryAsync(a => a.TruckId);

        return rows
            .Select(r =>
            {
                activeAssignments.TryGetValue(r.Truck.Id, out var assignment);
                return EntityMapper.ToResponse(r.Truck, r.ParcelCount, r.AssignedWeight, assignment);
            })
            .ToList();
    }

    private async Task<ActionResult?> FindDuplicate(string code, string registration, Guid? ignoreId)
    {
        var registrationLower = registration.ToLower();

        if (await _db.Trucks.AnyAsync(t => t.TruckCode == code && t.Id != ignoreId))
            return DuplicateProblem("Duplicate truck code", $"A truck with code '{code}' already exists.");

        if (await _db.Trucks.AnyAsync(t => t.RegistrationNumber.ToLower() == registrationLower && t.Id != ignoreId))
            return DuplicateProblem("Duplicate registration number",
                $"A truck with registration number '{registration}' already exists.");

        return null;
    }

    private ActionResult DuplicateProblem(string title, string detail)
    {
        return Conflict(new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = title,
            Detail = detail
        });
    }

    private static void CopyValues(CreateTruckRequest request, Truck truck)
    {
        EntityMapper.ApplyToEntity(request, truck);
    }

    // Rejects values that are not a real status (for example a number like 99).
    private ActionResult? CheckStatus(CreateTruckRequest request)
    {
        if (request.Status is not null && Enum.IsDefined(request.Status.Value))
            return null;

        ModelState.AddModelError(nameof(request.Status),
            "Status must be one of: Available, InUse, Maintenance.");
        return ValidationProblem(ModelState);
    }

    private static ProblemDetails NotFoundProblem(Guid id) => new()
    {
        Status = StatusCodes.Status404NotFound,
        Title = "Truck not found",
        Detail = $"No truck exists with id '{id}'."
    };
}
