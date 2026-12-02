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

    [Range(0.01, 9999, ErrorMessage = "Length must be a positive number of metres.")]
    public decimal Length { get; set; }

    [Range(0.01, 9999, ErrorMessage = "Width must be a positive number of metres.")]
    public decimal Width { get; set; }

    [Range(0.01, 9999, ErrorMessage = "Height must be a positive number of metres.")]
    public decimal Height { get; set; }

    [Range(0.01, 99999999, ErrorMessage = "Max weight capacity must be a positive number of kilograms.")]
    public decimal MaxWeightCapacity { get; set; }

    [Required(ErrorMessage = "Status is required (Available, InUse, Maintenance).")]
    public TruckStatus? Status { get; set; }
}
