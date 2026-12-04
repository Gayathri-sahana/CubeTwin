namespace CubeTwin.Api.Models;

// Join entity connecting a delivery route stop with an existing parcel.
public class RouteStopParcel
{
    public Guid Id { get; set; }
    public Guid RouteStopId { get; set; }
    public Guid ParcelId { get; set; }
    public DateTimeOffset AssignedAt { get; set; }

    public RouteStop RouteStop { get; set; } = null!;
    public Parcel Parcel { get; set; } = null!;
}
