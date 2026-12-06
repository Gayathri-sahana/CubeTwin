using System.ComponentModel.DataAnnotations;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

public class GenerateLoadPlanRequest
{
    [Required]
    public Guid TruckId { get; set; }

    public Guid? RouteId { get; set; }

    public List<Guid>? ParcelIds { get; set; }

    public bool IncludeAllEligible { get; set; }

    public bool SaveAsDraft { get; set; } = true;
}

public class LoadPlanItemResponse
{
    public Guid Id { get; set; }
    public Guid ParcelId { get; set; }
    public string TrackingNumber { get; set; } = string.Empty;
    public string Destination { get; set; } = string.Empty;
    public int DeliverySequence { get; set; }
    public int? RouteStopSequence { get; set; }
    public string? RouteStopName { get; set; }
    public bool Fragile { get; set; }
    public int LoadingSequence { get; set; }
    public bool IsPlaced { get; set; }
    public string? UnplacedReason { get; set; }
    public decimal PositionXM { get; set; }
    public decimal PositionYM { get; set; }
    public decimal PositionZM { get; set; }
    public decimal OrientedLengthM { get; set; }
    public decimal OrientedWidthM { get; set; }
    public decimal OrientedHeightM { get; set; }
    public int RotationYawDeg { get; set; }
    public decimal WeightKg { get; set; }
    public decimal VolumeM3 { get; set; }
}

public class LoadPlanResponse
{
    public Guid? Id { get; set; }
    public string PlanCode { get; set; } = string.Empty;
    public bool IsSaved { get; set; }
    public Guid TruckId { get; set; }
    public string TruckCode { get; set; } = string.Empty;
    public Guid? RouteId { get; set; }
    public string? RouteCode { get; set; }
    public string? RouteName { get; set; }
    public string RegistrationNumber { get; set; } = string.Empty;
    public decimal TruckLengthM { get; set; }
    public decimal TruckWidthM { get; set; }
    public decimal TruckHeightM { get; set; }
    public LoadingPlanStatus Status { get; set; }
    public int ParcelCount { get; set; }
    public int UnplacedCount { get; set; }
    public decimal TotalWeightKg { get; set; }
    public decimal MaxWeightCapacityKg { get; set; }
    public decimal RemainingWeightCapacityKg { get; set; }
    public decimal UsedVolumeM3 { get; set; }
    public decimal TruckVolumeM3 { get; set; }
    public decimal RemainingVolumeM3 { get; set; }
    public decimal VolumeUtilizationPct { get; set; }
    public decimal WeightUtilizationPct { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public List<LoadPlanItemResponse> PlacedParcels { get; set; } = new();
    public List<LoadPlanItemResponse> UnplacedParcels { get; set; } = new();
}
