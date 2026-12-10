namespace CubeTwin.Api.Models;

// Database entity. Property names match the frontend Parcel type.
public class Parcel
{
    public Guid Id { get; set; }
    public string TrackingNumber { get; set; } = string.Empty;
    public string Destination { get; set; } = string.Empty;
    public decimal Length { get; set; }   // metres (m)
    public decimal Width { get; set; }    // metres (m)
    public decimal Height { get; set; }   // metres (m)
    public decimal Weight { get; set; }   // kg
    public int DeliverySequence { get; set; }
    public bool Fragile { get; set; }
    public ParcelStatus Status { get; set; }
    public string? TruckId { get; set; }  // null = unassigned. Holds the assigned Truck.TruckCode.

    // Conveyor Vision & Load Planner metadata
    public string? Name { get; set; }
    public string? Category { get; set; }
    public string? Description { get; set; }
    public decimal VolumeCm3 { get; set; }
    public decimal VolumeM3 { get; set; }
    public RegistrationMethod RegistrationMethod { get; set; } = RegistrationMethod.MANUAL;
    public MeasurementStatus MeasurementStatus { get; set; } = MeasurementStatus.MANUAL;
    public string? ImageReference { get; set; }
    public string? SecondaryImageReference { get; set; }
    public decimal? ConfidenceScore { get; set; }
    public string? DetectionMetadataJson { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public Truck? Truck { get; set; }     // loaded only when needed; not part of the API response
}
