using CubeTwin.Api.DTOs;
using CubeTwin.Api.Services.Auth;

namespace CubeTwin.Api.Services;

public interface IDriverPortalService
{
    Task<AuthServiceResult<DriverPortalDashboardResponse>> GetDashboardAsync(
        Guid userId,
        Guid claimDriverId,
        CancellationToken ct = default);

    Task<AuthServiceResult<RouteDetailResponse>> GetRouteDetailAsync(
        Guid userId,
        Guid claimDriverId,
        Guid routeId,
        CancellationToken ct = default);

    Task<AuthServiceResult<RouteStopResponse>> UpdateStopStatusAsync(
        Guid userId,
        Guid claimDriverId,
        Guid routeId,
        Guid stopId,
        DriverStopStatusUpdateRequest request,
        CancellationToken ct = default);

    Task<AuthServiceResult<AlertDetailResponse>> ReportDeliveryExceptionAsync(
        Guid userId,
        Guid claimDriverId,
        Guid routeId,
        Guid stopId,
        Guid parcelId,
        ReportDeliveryExceptionRequest request,
        CancellationToken ct = default);
}
