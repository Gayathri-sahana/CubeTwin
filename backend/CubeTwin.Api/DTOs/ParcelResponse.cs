using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

// Response shape. JSON is camelCase and matches the frontend Parcel type;
// truckId is null when unassigned.
public class ParcelResponse
{
    public Guid Id { get; set; }
    public string TrackingNumber { get; set; } = string.Empty;
    public string Destination { get; set; } = string.Empty;
    public decimal Length { get; set; }
    public decimal Width { get; set; }
    public decimal Height { get; set; }
    public decimal Weight { get; set; }
    public int DeliverySequence { get; set; }
    public bool Fragile { get; set; }
    public ParcelStatus Status { get; set; }
    public string? TruckId { get; set; }

    public static ParcelResponse FromParcel(Parcel p) => new()
    {
        Id = p.Id,
        TrackingNumber = p.TrackingNumber,
        Destination = p.Destination,
        Length = p.Length,
        Width = p.Width,
        Height = p.Height,
        Weight = p.Weight,
        DeliverySequence = p.DeliverySequence,
        Fragile = p.Fragile,
        Status = p.Status,
        TruckId = p.TruckId
    };
}
