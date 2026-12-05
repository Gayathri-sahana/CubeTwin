using System.ComponentModel.DataAnnotations;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

// Request body for POST /api/trucks
public class CreateTruckRequest
{
    [Required, StringLength(20)]
    public string TruckCode { get; set; } = string.Empty;

    [Required, StringLength(30)]
    public string RegistrationNumber { get; set; } = string.Empty;

    [Required, StringLength(50)]
    public string TruckType { get; set; } = string.Empty;

    [Range(0.01, 1000, ErrorMessage = "Length must be a positive number of metres.")]
    public decimal LengthM { get; set; }

    [Range(0.01, 1000, ErrorMessage = "Width must be a positive number of metres.")]
    public decimal WidthM { get; set; }

    [Range(0.01, 1000, ErrorMessage = "Height must be a positive number of metres.")]
    public decimal HeightM { get; set; }

    [Range(0.01, 99999999, ErrorMessage = "Max weight capacity must be a positive number of kilograms.")]
    public decimal MaxWeightCapacityKg { get; set; }

    [Required(ErrorMessage = "Status is required (Available, InUse, Maintenance).")]
    public TruckStatus? Status { get; set; }
}
