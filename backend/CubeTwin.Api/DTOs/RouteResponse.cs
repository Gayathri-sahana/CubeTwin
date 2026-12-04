using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

public class RouteTruckResponse
{
    public Guid Id { get; set; }
    public string TruckCode { get; set; } = string.Empty;
    public string RegistrationNumber { get; set; } = string.Empty;
    public string TruckType { get; set; } = string.Empty;
    public decimal MaxWeightCapacity { get; set; }
    public TruckStatus Status { get; set; }
}

public class RouteStopParcelResponse
{
    public Guid ParcelId { get; set; }
    public string TrackingNumber { get; set; } = string.Empty;
    public string Destination { get; set; } = string.Empty;
    public decimal Weight { get; set; }
    public int DeliverySequence { get; set; }
    public bool Fragile { get; set; }
    public ParcelStatus Status { get; set; }
    public DateTimeOffset AssignedAt { get; set; }
}

public class RouteStopResponse
{
    public Guid Id { get; set; }
    public Guid RouteId { get; set; }
    public string StopName { get; set; } = string.Empty;
    public string Destination { get; set; } = string.Empty;
    public string? Address { get; set; }
    public int SequenceNumber { get; set; }
    public RouteStopStatus Status { get; set; }
    public DateTimeOffset? EstimatedArrival { get; set; }
    public DateTimeOffset? ActualArrival { get; set; }
    public int ParcelCount { get; set; }
    public decimal AssignedWeight { get; set; }
    public List<RouteStopParcelResponse> Parcels { get; set; } = new();
}

public class RouteSummaryResponse
{
    public Guid Id { get; set; }
    public string RouteCode { get; set; } = string.Empty;
    public string RouteName { get; set; } = string.Empty;
    public Guid TruckId { get; set; }
    public RouteTruckResponse Truck { get; set; } = null!;
    public RouteStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public int StopCount { get; set; }
    public int ParcelCount { get; set; }
    public decimal AssignedWeight { get; set; }
    public decimal RemainingWeight => Math.Max(0, Truck.MaxWeightCapacity - AssignedWeight);
}

public class RouteDetailResponse : RouteSummaryResponse
{
    public List<RouteStopResponse> Stops { get; set; } = new();
}
