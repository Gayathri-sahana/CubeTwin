namespace CubeTwin.Api.Models;

public class LoadingPlan
{
    public Guid Id { get; set; }
    public string PlanCode { get; set; } = string.Empty;
    public Guid TruckId { get; set; }
    public Truck? Truck { get; set; }
    public Guid? RouteId { get; set; }
    public Route? Route { get; set; }
    public LoadingPlanStatus Status { get; set; } = LoadingPlanStatus.Draft;
    public int ParcelCount { get; set; }
    public int UnplacedCount { get; set; }
    public decimal TotalWeightKg { get; set; }
    public decimal MaxWeightCapacityKg { get; set; }
    public decimal UsedVolumeM3 { get; set; }
    public decimal TruckVolumeM3 { get; set; }
    public decimal VolumeUtilizationPct { get; set; }
    public decimal WeightUtilizationPct { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public List<LoadingPlanItem> Items { get; set; } = new();
}
