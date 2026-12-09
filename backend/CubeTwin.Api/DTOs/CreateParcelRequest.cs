using System.ComponentModel.DataAnnotations;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

// Request body for POST /api/parcels
public class CreateParcelRequest
{
    [Required, StringLength(50), NoControlCharacters]
    public string TrackingNumber { get; set; } = string.Empty;

    [Required, StringLength(200)]
    public string Destination { get; set; } = string.Empty;

    [Range(0.0001, 1000, ErrorMessage = "Length must be a positive number of metres.")]
    public decimal LengthM { get; set; }

    [Range(0.0001, 1000, ErrorMessage = "Width must be a positive number of metres.")]
    public decimal WidthM { get; set; }

    [Range(0.0001, 1000, ErrorMessage = "Height must be a positive number of metres.")]
    public decimal HeightM { get; set; }

    [Range(0.01, 99999999, ErrorMessage = "Weight must be a positive number.")]
    public decimal WeightKg { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Delivery sequence must be a positive whole number.")]
    public int DeliverySequence { get; set; }

    public bool Fragile { get; set; }

    [Required(ErrorMessage = "Status is required (Received, Sorted, Loading, Loaded, Delivered, Exception).")]
    public ParcelStatus? Status { get; set; }

    [StringLength(20)]
    public string? TruckId { get; set; }

    public Guid? RouteId { get; set; }

    public Guid? RouteStopId { get; set; }

    public bool SyncRouteAssignment { get; set; }
}
