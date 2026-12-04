namespace CubeTwin.Api.Services;

/// <summary>
/// Configurable thresholds for deterministic AI Control Tower exception detection.
/// </summary>
public class ControlTowerOptions
{
    public const string SectionName = "ControlTower";

    public int MeasurementPendingThresholdMinutes { get; set; } = 30;
    public int UnassignedParcelThresholdMinutes { get; set; } = 60;
    public decimal TruckHighUtilizationThresholdPct { get; set; } = 90m;
    public int StaleLoadingPlanThresholdMinutes { get; set; } = 120;
}
