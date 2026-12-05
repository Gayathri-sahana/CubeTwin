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
public class TrucksController : ControllerBase
{
    private readonly CubeTwinDbContext _db;
    private readonly IAlertService _alerts;

    public TrucksController(CubeTwinDbContext db, IAlertService alerts)
    {
        _db = db;
        _alerts = alerts;
    }

    // GET /api/trucks
    [HttpGet]
    public async Task<ActionResult<List<TruckResponse>>> GetAll()
    {
        return await ToResponses(_db.Trucks.AsNoTracking())
            .OrderBy(t => t.TruckCode)
            .ToListAsync();
    }

    // GET /api/trucks/{id}
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TruckResponse>> GetById(Guid id)
    {
        var truck = await ToResponses(_db.Trucks.AsNoTracking().Where(t => t.Id == id))
            .FirstOrDefaultAsync();
        if (truck is null) return NotFound(NotFoundProblem(id));

        return truck;
    }

    // POST /api/trucks
    [HttpPost]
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

        var response = await ToResponses(_db.Trucks.AsNoTracking().Where(t => t.Id == truck.Id)).FirstAsync();
        return CreatedAtAction(nameof(GetById), new { id = truck.Id }, response);
    }

    // PUT /api/trucks/{id}
    [HttpPut("{id:guid}")]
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

        var parcels = await _db.Parcels
            .Where(p => p.TruckId == truck.TruckCode)
            .Select(p => p.Weight)
            .ToListAsync();

        // Parcels reference the truck by its code, so the code is locked while parcels use it.
        if (code != truck.TruckCode && parcels.Count > 0)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Truck code cannot be changed",
                Detail = $"Truck '{truck.TruckCode}' has {parcels.Count} assigned parcel(s). " +
                         "Reassign or remove them before changing the truck code."
            });
        }

        // The new capacity must still hold the parcels already assigned.
        var assignedWeight = parcels.Sum();
        if (request.MaxWeightCapacity < assignedWeight)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Capacity too low",
                Detail = $"Truck '{truck.TruckCode}' already carries {assignedWeight} kg. " +
                         $"Max weight capacity cannot be set below that ({request.MaxWeightCapacity} kg requested)."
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
                return Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Truck has active route",
                    Detail = $"Truck '{truck.TruckCode}' is assigned to active route '{activeRouteCode}' " +
                             "and cannot be moved to Maintenance."
                });
            }
        }

        var capacityChanged = request.MaxWeightCapacity != truck.MaxWeightCapacity;
        await using var transaction = capacityChanged
            ? await _db.Database.BeginTransactionAsync()
            : null;

        CopyValues(request, truck);
        try
        {
            await _db.SaveChangesAsync();
            if (capacityChanged)
            {
                await _alerts.SyncTruckCapacityAlertAsync(truck.TruckCode);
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

        return await ToResponses(_db.Trucks.AsNoTracking().Where(t => t.Id == id)).FirstAsync();
    }

    // DELETE /api/trucks/{id}
    [HttpDelete("{id:guid}")]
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
        return NoContent();
    }

    // ----- helpers -----

    // Adds the calculated fields (parcel count and weight) from the parcels table.
    private static IQueryable<TruckResponse> ToResponses(IQueryable<Truck> trucks)
    {
        return trucks.Select(t => new TruckResponse
        {
            Id = t.Id,
            TruckCode = t.TruckCode,
            RegistrationNumber = t.RegistrationNumber,
            TruckType = t.TruckType,
            Length = t.Length,
            Width = t.Width,
            Height = t.Height,
            MaxWeightCapacity = t.MaxWeightCapacity,
            Status = t.Status,
            ParcelCount = t.Parcels.Count(),
            AssignedWeight = t.Parcels.Sum(p => p.Weight)
        });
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
        truck.TruckCode = request.TruckCode.Trim().ToUpperInvariant();
        truck.RegistrationNumber = request.RegistrationNumber.Trim();
        truck.TruckType = request.TruckType.Trim();
        truck.Length = request.Length;
        truck.Width = request.Width;
        truck.Height = request.Height;
        truck.MaxWeightCapacity = request.MaxWeightCapacity;
        truck.Status = request.Status!.Value;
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
