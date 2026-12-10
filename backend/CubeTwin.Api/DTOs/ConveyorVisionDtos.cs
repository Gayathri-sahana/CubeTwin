using System.ComponentModel.DataAnnotations;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

public class ManualParcelRegistrationRequest
{
    [Required, StringLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string Category { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Description { get; set; }

    [StringLength(50), NoControlCharacters]
    public string? TrackingNumber { get; set; }

    [StringLength(200)]
    public string? Destination { get; set; }

    [Range(0.0001, 1000, ErrorMessage = "Length must be a positive number of metres.")]
    public decimal LengthM { get; set; }

    [Range(0.0001, 1000, ErrorMessage = "Width must be a positive number of metres.")]
    public decimal WidthM { get; set; }

    [Range(0.0001, 1000, ErrorMessage = "Height must be a positive number of metres.")]
    public decimal HeightM { get; set; }

    [Range(0.01, 99999999, ErrorMessage = "Weight must be a positive number of kilograms.")]
    public decimal WeightKg { get; set; }

    public bool Fragile { get; set; }

    public Guid? TruckId { get; set; }
    public Guid? RouteId { get; set; }
    public Guid? RouteStopId { get; set; }
}

public class UpdateEstimatedDimensionsRequest
{
    [Range(0.0001, 1000, ErrorMessage = "Length must be a positive number of metres.")]
    public decimal LengthM { get; set; }

    [Range(0.0001, 1000, ErrorMessage = "Width must be a positive number of metres.")]
    public decimal WidthM { get; set; }

    [Range(0.0001, 1000, ErrorMessage = "Height must be a positive number of metres.")]
    public decimal HeightM { get; set; }

    [Range(0.01, 99999999, ErrorMessage = "Weight must be a positive number of kilograms.")]
    public decimal WeightKg { get; set; }

    [StringLength(150)]
    public string? Name { get; set; }

    [StringLength(100)]
    public string? Category { get; set; }

    [StringLength(500)]
    public string? Description { get; set; }

    public bool Fragile { get; set; }

    public bool SyncRouteAssignment { get; set; }
    public Guid? TruckId { get; set; }
    public Guid? RouteId { get; set; }
    public Guid? RouteStopId { get; set; }
}

public class VerifyParcelMeasurementsRequest : UpdateEstimatedDimensionsRequest
{
    /// <summary>
    /// Explicit user confirmation required to transition status to VERIFIED.
    /// </summary>
    public bool ConfirmVerification { get; set; }
}

public class ProcessParcelImageRequest
{
    /// <summary>
    /// Optional known reference object type (e.g. "reference_card", "ruler", "calibration_marker")
    /// when overriding default detection class mapping.
    /// </summary>
    public string? ReferenceObjectType { get; set; }

    /// <summary>
    /// Optional known reference width in metres if using a custom reference object.
    /// </summary>
    [Range(0.001, 100)]
    public decimal? ReferenceWidthM { get; set; }
}

public record BoundingBoxDto(
    string Label,
    float Confidence,
    float X,
    float Y,
    float Width,
    float Height,
    bool IsReferenceObject);

public class DetectionResultDto
{
    public bool ModelAvailable { get; set; }
    public string? ModelUsed { get; set; }
    public string StatusMessage { get; set; } = string.Empty;
    public List<string> Warnings { get; set; } = new();
    public int ImageWidthPx { get; set; }
    public int ImageHeightPx { get; set; }
    public BoundingBoxDto? ParcelBox { get; set; }
    public BoundingBoxDto? ReferenceBox { get; set; }
    public List<BoundingBoxDto> Detections { get; set; } = new();
    public decimal? MetresPerPixel { get; set; }
    public decimal? EstimatedLengthM { get; set; }
    public decimal? EstimatedWidthM { get; set; }
    public decimal? EstimatedHeightM { get; set; }
    public bool RequiresManualHeight { get; set; } = true;
    public decimal? ConfidenceScore { get; set; }
    public bool PerspectiveCorrected { get; set; }
}

public class ConveyorVisionParcelResponse
{
    public Guid Id { get; set; }
    public string TrackingNumber { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Destination { get; set; } = string.Empty;
    public decimal LengthM { get; set; }
    public decimal WidthM { get; set; }
    public decimal HeightM { get; set; }
    public decimal WeightKg { get; set; }
    public decimal VolumeCm3 { get; set; }
    public decimal VolumeM3 { get; set; }
    public bool Fragile { get; set; }
    public Guid? TruckId { get; set; }
    public int? DeliverySequence { get; set; }
    public Guid? RouteId { get; set; }
    public string? RouteCode { get; set; }
    public string? RouteName { get; set; }
    public Guid? RouteStopId { get; set; }
    public int? RouteStopSequence { get; set; }
    public string? RouteStopName { get; set; }
    public ParcelStatus Status { get; set; }
    public RegistrationMethod RegistrationMethod { get; set; }
    public MeasurementStatus MeasurementStatus { get; set; }
    public bool AiDetected { get; set; }
    public string? ImageReference { get; set; }
    public string? SecondaryImageReference { get; set; }
    public decimal? ConfidenceScore { get; set; }
    public DetectionResultDto? DetectionResult { get; set; }
    public bool ReadyForLoadPlanner { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public class ConveyorVisionDashboardDto
{
    public int TotalParcels { get; set; }
    public int ManualParcels { get; set; }
    public int ImageProcessedParcels { get; set; }
    public int PendingVerificationCount { get; set; }
    public int VerifiedParcels { get; set; }
    public int LoadPlannerReadyCount { get; set; }
    public bool ModelAvailable { get; set; }
    public string ModelStatusMessage { get; set; } = string.Empty;
    public List<ConveyorVisionParcelResponse> RecentParcels { get; set; } = new();
}
