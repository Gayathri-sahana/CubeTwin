using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

public class TruckResponse
{
    public Guid Id { get; set; }
    public string TruckCode { get; set; } = string.Empty;
    public string RegistrationNumber { get; set; } = string.Empty;
    public string TruckType { get; set; } = string.Empty;
    public decimal LengthM { get; set; }           // metres
    public decimal WidthM { get; set; }            // metres
    public decimal HeightM { get; set; }           // metres
    public decimal MaxWeightCapacityKg { get; set; }  // kg
    public TruckStatus Status { get; set; }

    // Calculated from the parcels currently assigned to the truck (never stored).
    public int ParcelCount { get; set; }
    public decimal AssignedWeight { get; set; }     // kg
    public decimal RemainingWeight => Math.Max(0, MaxWeightCapacityKg - AssignedWeight); // kg, never negative

    // Active one-to-one driver assignment (null when unassigned).
    public Guid? AssignedDriverId { get; set; }
    public string? AssignedDriverCode { get; set; }
    public string? AssignedDriverName { get; set; }
    public string? AssignedDriverPhoneNumber { get; set; }
    public string? AssignedDriverLicenceStatus { get; set; }
}
