namespace CubeTwin.Api.Models;

// Database entity for an ordered delivery stop within a route.
public class RouteStop
{
    public Guid Id { get; set; }
    public Guid RouteId { get; set; }
    public string StopName { get; set; } = string.Empty;
    public string Destination { get; set; } = string.Empty;
    public string? Address { get; set; }
    public int SequenceNumber { get; set; }
    public RouteStopStatus Status { get; set; } = RouteStopStatus.Pending;
    public DateTimeOffset? EstimatedArrival { get; set; }
    public DateTimeOffset? ActualArrival { get; set; }

    public Route Route { get; set; } = null!;
    public List<RouteStopParcel> StopParcels { get; set; } = new();
}
