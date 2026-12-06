namespace CubeTwin.Api.Models;

public class LoadingPlanItem
{
    public Guid Id { get; set; }
    public Guid LoadingPlanId { get; set; }
    public LoadingPlan? LoadingPlan { get; set; }
    public Guid ParcelId { get; set; }
    public Parcel? Parcel { get; set; }
    public int LoadingSequence { get; set; }
    public int? RouteStopSequence { get; set; }
    public string? RouteStopName { get; set; }
    public bool IsPlaced { get; set; }
    public string? UnplacedReason { get; set; }
    public decimal PositionXM { get; set; }
    public decimal PositionYM { get; set; }
    public decimal PositionZM { get; set; }
    public decimal OrientedLengthM { get; set; }
    public decimal OrientedWidthM { get; set; }
    public decimal OrientedHeightM { get; set; }
    public int RotationYawDeg { get; set; }
}
