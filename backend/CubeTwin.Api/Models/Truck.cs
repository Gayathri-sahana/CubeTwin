namespace CubeTwin.Api.Models;

// Database entity for a truck in the simulated fleet.
public class Truck
{
    public Guid Id { get; set; }
    public string TruckCode { get; set; } = string.Empty;           // e.g. TRK-104 (unique)
    public string RegistrationNumber { get; set; } = string.Empty;  // unique
    public string TruckType { get; set; } = string.Empty;           // e.g. Van, Box Truck, Trailer
    public decimal Length { get; set; }             // metres
    public decimal Width { get; set; }              // metres
    public decimal Height { get; set; }             // metres
    public decimal MaxWeightCapacity { get; set; }  // kg
    public TruckStatus Status { get; set; }

    // Parcels assigned to this truck (matched by Parcel.TruckId == TruckCode).
    public List<Parcel> Parcels { get; set; } = new();
}
