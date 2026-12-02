using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

public class TruckResponse
{
    public Guid Id { get; set; }
    public string TruckCode { get; set; } = string.Empty;
    public string RegistrationNumber { get; set; } = string.Empty;
    public string TruckType { get; set; } = string.Empty;
    public decimal Length { get; set; }             // metres
    public decimal Width { get; set; }              // metres
    public decimal Height { get; set; }             // metres
    public decimal MaxWeightCapacity { get; set; }  // kg
    public TruckStatus Status { get; set; }

    // Calculated from the parcels currently assigned to the truck (never stored).
    public int ParcelCount { get; set; }
    public decimal AssignedWeight { get; set; }     // kg
    public decimal RemainingWeight => Math.Max(0, MaxWeightCapacity - AssignedWeight); // kg, never negative
}
