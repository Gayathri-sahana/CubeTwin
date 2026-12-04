using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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
    private readonly IControlTowerNotificationService? _notifications;

    public ParcelsController(
        CubeTwinDbContext db,
        IControlTowerNotificationService? notifications = null)
    {
        _db = db;
        _notifications = notifications;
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

        _db.Parcels.Add(parcel);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Another request may have saved the same tracking number at the same time.
            if (await TrackingNumberExists(trackingNumber, null))
                return DuplicateTrackingNumber(trackingNumber);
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

        var previousStatus = parcel.Status;
        CopyValues(request, parcel);
        parcel.TruckId = truckCode;
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            if (await TrackingNumberExists(trackingNumber, id))
                return DuplicateTrackingNumber(trackingNumber);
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

        _db.Parcels.Remove(parcel);
        await _db.SaveChangesAsync();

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

        // Weight already on the truck, not counting this parcel (when it is being updated).
        var assignedWeight = await _db.Parcels
            .Where(p => p.TruckId == truck.TruckCode && p.Id != ignoreParcelId)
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
            "Status must be one of: Received, Sorted, Loading, Loaded, Exception.");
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
}
