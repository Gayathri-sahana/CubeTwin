namespace CubeTwin.Api.DTOs;

public enum UnplacedReason
{
    ExceedsBayDimensions,
    ExceedsWeightCapacity,
    NoValidSpace,
    UnsupportedPlacement,
    LifoAccessibilityViolation
}

public class OccupiedSpaceInput
{
    public decimal PositionXMm { get; set; }
    public decimal PositionYMm { get; set; }
    public decimal PositionZMm { get; set; }
    public decimal OrientedLengthMm { get; set; }
    public decimal OrientedWidthMm { get; set; }
    public decimal OrientedHeightMm { get; set; }
    public bool Fragile { get; set; }
    public Guid? RouteId { get; set; }
    public int? StopSequence { get; set; }
}

public class PackingTruckInput
{
    public Guid TruckId { get; set; }
    public string TruckCode { get; set; } = string.Empty;
    public decimal LengthMm { get; set; }
    public decimal WidthMm { get; set; }
    public decimal HeightMm { get; set; }
    public decimal MaxWeightCapacityKg { get; set; }
    public bool EnforceRouteLifo { get; set; }
    public Guid? TargetRouteId { get; set; }
    public List<OccupiedSpaceInput> ExistingObstacles { get; set; } = [];
}

public class PackingParcelInput
{
    public Guid ParcelId { get; set; }
    public string TrackingNumber { get; set; } = string.Empty;
    public decimal LengthMm { get; set; }
    public decimal WidthMm { get; set; }
    public decimal HeightMm { get; set; }
    public decimal WeightKg { get; set; }
    public int DeliverySequence { get; set; }
    public bool Fragile { get; set; }
}

public class PlacedParcelResult
{
    public Guid ParcelId { get; set; }
    public string TrackingNumber { get; set; } = string.Empty;
    public int DeliverySequence { get; set; }
    public bool Fragile { get; set; }
    public int LoadingSequence { get; set; }
    public decimal PositionXMm { get; set; }
    public decimal PositionYMm { get; set; }
    public decimal PositionZMm { get; set; }
    public decimal OrientedLengthMm { get; set; }
    public decimal OrientedWidthMm { get; set; }
    public decimal OrientedHeightMm { get; set; }
    public int RotationYawDeg { get; set; }
    public decimal WeightKg { get; set; }
    public decimal VolumeM3 { get; set; }
}

public class UnplacedParcelResult
{
    public Guid ParcelId { get; set; }
    public string TrackingNumber { get; set; } = string.Empty;
    public int DeliverySequence { get; set; }
    public bool Fragile { get; set; }
    public decimal LengthMm { get; set; }
    public decimal WidthMm { get; set; }
    public decimal HeightMm { get; set; }
    public decimal WeightKg { get; set; }
    public UnplacedReason Reason { get; set; }
    public string ReasonDetail { get; set; } = string.Empty;
}

public class LoadPackingResult
{
    public Guid TruckId { get; set; }
    public string TruckCode { get; set; } = string.Empty;
    public decimal TruckLengthMm { get; set; }
    public decimal TruckWidthMm { get; set; }
    public decimal TruckHeightMm { get; set; }
    public decimal MaxWeightCapacityKg { get; set; }
    public decimal TotalLoadedWeightKg { get; set; }
    public decimal RemainingWeightCapacityKg { get; set; }
    public decimal TruckVolumeM3 { get; set; }
    public decimal UsedVolumeM3 { get; set; }
    public decimal RemainingVolumeM3 { get; set; }
    public decimal VolumeUtilizationPct { get; set; }
    public decimal WeightUtilizationPct { get; set; }
    public List<PlacedParcelResult> PlacedParcels { get; set; } = new();
    public List<UnplacedParcelResult> UnplacedParcels { get; set; } = new();
}
