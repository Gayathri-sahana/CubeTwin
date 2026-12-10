namespace CubeTwin.Api.Models;

/// <summary>
/// Tracks active and historical one-to-one assignments between a driver and a truck.
/// </summary>
public class DriverAssignment
{
    public Guid Id { get; set; }

    public Guid DriverId { get; set; }

    public Guid TruckId { get; set; }

    public DateTime AssignedAtUtc { get; set; }

    public DateTime? ReleasedAtUtc { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    public Driver? Driver { get; set; }

    public Truck? Truck { get; set; }
}
