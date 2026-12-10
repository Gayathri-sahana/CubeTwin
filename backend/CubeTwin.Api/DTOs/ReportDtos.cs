namespace CubeTwin.Api.DTOs;

public sealed record ReportSummaryResponse
{
    public DateTime? FromUtc { get; init; }
    public DateTime? ToUtc { get; init; }
    public DateTime GeneratedAtUtc { get; init; }

    // Parcels
    public int TotalParcels { get; init; }
    public int DeliveredParcels { get; init; }
    public int ExceptionParcels { get; init; }
    public decimal DeliveryCompletionRatePct { get; init; }
    public decimal DeliveryExceptionRatePct { get; init; }

    // Fleet
    public int TotalTrucks { get; init; }
    public int AvailableTrucks { get; init; }
    public int MaintenanceTrucks { get; init; }
    public decimal TotalFleetWeightCapacityKg { get; init; }
    public decimal ActiveAssignedWeightKg { get; init; }
    public decimal FleetWeightUtilizationPct { get; init; }

    // 3D Load Plans (Confirmed / Dispatched only)
    public int ConfirmedOrDispatchedPlanCount { get; init; }
    public decimal? AvgLoadPlanVolumeUtilizationPct { get; init; }
    public decimal? LoadPlanPlacementSuccessRatePct { get; init; }

    // Routes & Stops (Cancelled excluded from RouteCompletionRatePct)
    public int NonCancelledRouteCount { get; init; }
    public int CompletedRouteCount { get; init; }
    public int CancelledRouteCount { get; init; }
    public decimal RouteCompletionRatePct { get; init; }
    public int CompletedStopCount { get; init; }
    public int SkippedStopCount { get; init; }
    public int PendingStopCount { get; init; }
    public int ArrivedStopCount { get; init; }
    public decimal StopCompletionRatePct { get; init; }
    public decimal? OnTimeStopArrivalRatePct { get; init; }

    // Conveyor Vision
    public int ImageParcelCount { get; init; }
    public int VerifiedImageParcelCount { get; init; }
    public decimal VisionVerificationRatePct { get; init; }
    public decimal? AverageAiConfidencePct { get; init; }

    // Alerts
    public int TotalAlertCount { get; init; }
    public int ActiveAlertCount { get; init; }
    public int ResolvedAlertCount { get; init; }
    public int DismissedAlertCount { get; init; }
    public double? MeanTimeToResolveMinutes { get; init; }
}

public sealed record DailyParcelTrendDto
{
    public string Date { get; init; } = string.Empty; // yyyy-MM-dd (UTC CreatedAtUtc)
    public int IntakeCount { get; init; }
    public int DeliveredStatusCount { get; init; }
    public int ExceptionStatusCount { get; init; }
    public decimal TotalWeightKg { get; init; }
    public decimal TotalVolumeM3 { get; init; }
}

public sealed record BreakdownCountDto
{
    public string Key { get; init; } = string.Empty;
    public int Count { get; init; }
    public decimal SharePct { get; init; }
}

public sealed record CategoryDistributionDto
{
    public string Category { get; init; } = string.Empty;
    public int Count { get; init; }
    public decimal TotalWeightKg { get; init; }
    public decimal TotalVolumeM3 { get; init; }
}

public sealed record DestinationDistributionDto
{
    public string Destination { get; init; } = string.Empty;
    public int Count { get; init; }
    public int DeliveredCount { get; init; }
    public int ExceptionCount { get; init; }
}

public sealed record ParcelAnalyticsResponse
{
    public DateTime? FromUtc { get; init; }
    public DateTime? ToUtc { get; init; }
    public int TotalParcels { get; init; }
    public string TimestampNote { get; init; } = "Daily trend is grouped by parcel intake date (CreatedAtUtc); Parcel records do not store a separate DeliveredAtUtc timestamp.";
    public List<DailyParcelTrendDto> DailyIntakeTrends { get; init; } = [];
    public List<BreakdownCountDto> StatusBreakdown { get; init; } = [];
    public List<CategoryDistributionDto> CategoryDistribution { get; init; } = [];
    public List<DestinationDistributionDto> DestinationDistribution { get; init; } = [];
}

public sealed record TruckUtilizationReportDto
{
    public Guid TruckId { get; init; }
    public string TruckCode { get; init; } = string.Empty;
    public string TruckType { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public decimal MaxWeightCapacityKg { get; init; }
    public decimal ActiveAssignedWeightKg { get; init; }
    public decimal RemainingWeightCapacityKg { get; init; }
    public decimal WeightUtilizationPct { get; init; }
    public int ActiveParcelCount { get; init; }
    public int ConfirmedOrDispatchedPlanCount { get; init; }
    public decimal? AvgPlanVolumeUtilizationPct { get; init; }
    public decimal? AvgPlanWeightUtilizationPct { get; init; }
}

public sealed record RoutePerformanceReportDto
{
    public Guid RouteId { get; init; }
    public string RouteCode { get; init; } = string.Empty;
    public string RouteName { get; init; } = string.Empty;
    public string TruckCode { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public int TotalStops { get; init; }
    public int CompletedStops { get; init; }
    public int SkippedStops { get; init; }
    public int PendingStops { get; init; }
    public int ArrivedStops { get; init; }
    public int AssignedParcelCount { get; init; }
}

public sealed record FleetUtilizationResponse
{
    public DateTime? FromUtc { get; init; }
    public DateTime? ToUtc { get; init; }
    public decimal FleetWeightUtilizationPct { get; init; }
    public decimal? AvgLoadPlanVolumeUtilizationPct { get; init; }
    public decimal? LoadPlanPlacementSuccessRatePct { get; init; }
    public int NonCancelledRouteCount { get; init; }
    public int CompletedRouteCount { get; init; }
    public int CancelledRouteCount { get; init; }
    public decimal RouteCompletionRatePct { get; init; }
    public decimal StopCompletionRatePct { get; init; }
    public int StopsWithTimingDataCount { get; init; }
    public decimal? OnTimeStopArrivalRatePct { get; init; }
    public List<TruckUtilizationReportDto> Trucks { get; init; } = [];
    public List<RoutePerformanceReportDto> Routes { get; init; } = [];
}

public sealed record VisionVerificationFunnelDto
{
    public int TotalImageParcels { get; init; }
    public int PendingCount { get; init; }
    public int EstimatedCount { get; init; }
    public int VerifiedCount { get; init; }
    public decimal VerificationRatePct { get; init; }
}

public sealed record ConfidenceDistributionDto
{
    public int ScoredParcelCount { get; init; }
    public int UnscoredImageParcelCount { get; init; }
    public decimal? AverageConfidencePct { get; init; }
    public int HighConfidenceCount { get; init; }   // >= 0.80
    public int MediumConfidenceCount { get; init; } // 0.50 .. < 0.80
    public int LowConfidenceCount { get; init; }    // < 0.50
}

public sealed record VisionAlertsAnalyticsResponse
{
    public DateTime? FromUtc { get; init; }
    public DateTime? ToUtc { get; init; }
    public List<BreakdownCountDto> RegistrationMethodBreakdown { get; init; } = [];
    public VisionVerificationFunnelDto VerificationFunnel { get; init; } = new();
    public ConfidenceDistributionDto ConfidenceDistribution { get; init; } = new();
    public int TotalAlerts { get; init; }
    public int ActiveAlerts { get; init; }
    public int ResolvedAlerts { get; init; }
    public int DismissedAlerts { get; init; }
    public double? MeanTimeToResolveMinutes { get; init; }
    public List<BreakdownCountDto> AlertSeverityBreakdown { get; init; } = [];
    public List<BreakdownCountDto> AlertCategoryBreakdown { get; init; } = [];
    public List<BreakdownCountDto> AlertStatusBreakdown { get; init; } = [];
}

public sealed record ReportExportResult
{
    public byte[] Content { get; init; } = [];
    public string ContentType { get; init; } = "text/csv";
    public string FileName { get; init; } = string.Empty;
}

public sealed record ReportExportEnvelopeDto<T>
{
    public string ExportType { get; init; } = string.Empty;
    public DateTime? FromUtc { get; init; }
    public DateTime? ToUtc { get; init; }
    public DateTime GeneratedAtUtc { get; init; }
    public int RowCount { get; init; }
    public List<T> Records { get; init; } = [];
}

public sealed record ParcelExportRowDto
{
    public string TrackingNumber { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Destination { get; init; } = string.Empty;
    public decimal LengthM { get; init; }
    public decimal WidthM { get; init; }
    public decimal HeightM { get; init; }
    public decimal WeightKg { get; init; }
    public decimal VolumeM3 { get; init; }
    public int DeliverySequence { get; init; }
    public bool Fragile { get; init; }
    public string Status { get; init; } = string.Empty;
    public string TruckCode { get; init; } = string.Empty;
    public string RegistrationMethod { get; init; } = string.Empty;
    public string MeasurementStatus { get; init; } = string.Empty;
    public decimal? ConfidenceScore { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime UpdatedAtUtc { get; init; }
}

public sealed record TruckExportRowDto
{
    public string TruckCode { get; init; } = string.Empty;
    public string RegistrationNumber { get; init; } = string.Empty;
    public string TruckType { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public decimal LengthM { get; init; }
    public decimal WidthM { get; init; }
    public decimal HeightM { get; init; }
    public decimal MaxWeightCapacityKg { get; init; }
    public decimal ActiveAssignedWeightKg { get; init; }
    public decimal RemainingWeightCapacityKg { get; init; }
    public decimal WeightUtilizationPct { get; init; }
    public int ActiveParcelCount { get; init; }
}

public sealed record RouteExportRowDto
{
    public string RouteCode { get; init; } = string.Empty;
    public string RouteName { get; init; } = string.Empty;
    public string TruckCode { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public int TotalStops { get; init; }
    public int CompletedStops { get; init; }
    public int SkippedStops { get; init; }
    public int PendingStops { get; init; }
    public int ArrivedStops { get; init; }
    public int AssignedParcelCount { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime UpdatedAtUtc { get; init; }
}

public sealed record LoadingPlanExportRowDto
{
    public string PlanCode { get; init; } = string.Empty;
    public string TruckCode { get; init; } = string.Empty;
    public string RouteCode { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public int ParcelCount { get; init; }
    public int UnplacedCount { get; init; }
    public decimal TotalWeightKg { get; init; }
    public decimal MaxWeightCapacityKg { get; init; }
    public decimal UsedVolumeM3 { get; init; }
    public decimal TruckVolumeM3 { get; init; }
    public decimal VolumeUtilizationPct { get; init; }
    public decimal WeightUtilizationPct { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime UpdatedAtUtc { get; init; }
}

public sealed record AlertExportRowDto
{
    public string AlertCode { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string AlertType { get; init; } = string.Empty;
    public string Severity { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string ParcelTrackingNumber { get; init; } = string.Empty;
    public string TruckCode { get; init; } = string.Empty;
    public string RouteCode { get; init; } = string.Empty;
    public string RouteStopName { get; init; } = string.Empty;
    public int EscalationLevel { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime? AcknowledgedAtUtc { get; init; }
    public DateTime? ResolvedAtUtc { get; init; }
}
