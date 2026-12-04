using System.ComponentModel.DataAnnotations;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

// Request body for POST /api/parcels
public class CreateParcelRequest
{
    [Required, StringLength(50)]
    public string TrackingNumber { get; set; } = string.Empty;

    [Required, StringLength(200)]
    public string Destination { get; set; } = string.Empty;

    [Range(0.01, 999999, ErrorMessage = "Length must be a positive number.")]
    public decimal Length { get; set; }

    [Range(0.01, 999999, ErrorMessage = "Width must be a positive number.")]
    public decimal Width { get; set; }

    [Range(0.01, 999999, ErrorMessage = "Height must be a positive number.")]
    public decimal Height { get; set; }

    [Range(0.01, 99999999, ErrorMessage = "Weight must be a positive number.")]
    public decimal Weight { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Delivery sequence must be a positive whole number.")]
    public int DeliverySequence { get; set; }

    public bool Fragile { get; set; }

    [Required(ErrorMessage = "Status is required (Received, Sorted, Loading, Loaded, Delivered, Exception).")]
    public ParcelStatus? Status { get; set; }

    [StringLength(20)]
    public string? TruckId { get; set; }
}
