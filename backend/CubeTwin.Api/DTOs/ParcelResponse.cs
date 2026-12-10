using CubeTwin.Api.Models;
using CubeTwin.Api.Services;

namespace CubeTwin.Api.DTOs;

// Response shape. JSON is camelCase and uses canonical units (m, kg);
// truckId is null when unassigned.
public class ParcelResponse
{
    public Guid Id { get; set; }
    public string TrackingNumber { get; set; } = string.Empty;
    public string Destination { get; set; } = string.Empty;
    public decimal LengthM { get; set; }
    public decimal WidthM { get; set; }
    public decimal HeightM { get; set; }
    public decimal WeightKg { get; set; }
    public int DeliverySequence { get; set; }
    public bool Fragile { get; set; }
    public ParcelStatus Status { get; set; }
    public string? TruckId { get; set; }
    public Guid? RouteId { get; set; }
    public string? RouteCode { get; set; }
    public string? RouteName { get; set; }
    public Guid? RouteStopId { get; set; }
    public int? RouteStopSequence { get; set; }
    public string? RouteStopName { get; set; }

    public static ParcelResponse FromParcel(Parcel p) => EntityMapper.ToResponse(p);
}
