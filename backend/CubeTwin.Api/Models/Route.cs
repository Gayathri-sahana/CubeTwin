namespace CubeTwin.Api.Models;

// Database entity for a simulated delivery route assigned to a truck.
public class Route
{
    public Guid Id { get; set; }
    public string RouteCode { get; set; } = string.Empty; // e.g. RT-101 (unique, stored upper-case)
    public string RouteName { get; set; } = string.Empty;
    public Guid TruckId { get; set; }
    public RouteStatus Status { get; set; } = RouteStatus.Planned;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public Truck Truck { get; set; } = null!;
    public List<RouteStop> Stops { get; set; } = new();
}
