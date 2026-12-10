using CubeTwin.Api.DTOs;

namespace CubeTwin.Api.Services;

public interface IReportAnalyticsService
{
    Task<ReportSummaryResponse> GetSummaryAsync(DateTime? from, DateTime? to, CancellationToken ct = default);
    Task<ParcelAnalyticsResponse> GetParcelAnalyticsAsync(DateTime? from, DateTime? to, CancellationToken ct = default);
    Task<FleetUtilizationResponse> GetFleetUtilizationAsync(DateTime? from, DateTime? to, CancellationToken ct = default);
    Task<VisionAlertsAnalyticsResponse> GetVisionAlertsAnalyticsAsync(DateTime? from, DateTime? to, CancellationToken ct = default);
    Task<ReportExportResult> ExportAsync(string type, string format, DateTime? from, DateTime? to, CancellationToken ct = default);
}
