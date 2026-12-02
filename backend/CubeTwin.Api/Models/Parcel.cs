namespace CubeTwin.Api.Models;

// Database entity. Property names match the frontend Parcel type.
public class Parcel
{
    public Guid Id { get; set; }
    public string TrackingNumber { get; set; } = string.Empty;
    public string Destination { get; set; } = string.Empty;
    public decimal Length { get; set; }   // cm
    public decimal Width { get; set; }    // cm
    public decimal Height { get; set; }   // cm
    public decimal Weight { get; set; }   // kg
    public int DeliverySequence { get; set; }
    public bool Fragile { get; set; }
    public ParcelStatus Status { get; set; }
    public string? TruckId { get; set; }  // null = unassigned. Holds the assigned Truck.TruckCode.

    public Truck? Truck { get; set; }     // loaded only when needed; not part of the API response
}
