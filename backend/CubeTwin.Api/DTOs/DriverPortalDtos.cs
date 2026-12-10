using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

public record DriverPortalProfileResponse(
    Guid DriverId,
    string DriverCode,
    string FullName,
    string? PhoneNumber,
    DateOnly? LicenceExpiryDate,
    string LicenceStatus,
    bool IsActive);

public record DriverPortalDashboardResponse(
    DriverPortalProfileResponse Driver,
    DriverAssignedTruckInfo? CurrentAssignment,
    IReadOnlyList<RouteSummaryResponse> Routes,
    IReadOnlyList<DriverAssignmentHistoryResponse> AssignmentHistory);

public record DriverStopStatusUpdateRequest(
    RouteStopStatus Status,
    DateTimeOffset? ActualArrival = null);
