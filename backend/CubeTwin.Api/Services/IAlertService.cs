using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.Services;

public class AlertServiceResult<T>
{
    public bool Succeeded { get; init; }
    public int StatusCode { get; init; }
    public bool Deduplicated { get; init; }
    public T? Data { get; init; }
    public string? ErrorTitle { get; init; }
    public string? ErrorDetail { get; init; }
    public Dictionary<string, string[]>? ValidationErrors { get; init; }

    public static AlertServiceResult<T> Ok(T data, bool deduplicated = false) => new()
    {
        Succeeded = true,
        StatusCode = StatusCodes.Status200OK,
        Deduplicated = deduplicated,
        Data = data
    };

    public static AlertServiceResult<T> Created(T data) => new()
    {
        Succeeded = true,
        StatusCode = StatusCodes.Status201Created,
        Data = data
    };

    public static AlertServiceResult<T> Validation(string field, string message) => new()
    {
        Succeeded = false,
        StatusCode = StatusCodes.Status400BadRequest,
        ErrorTitle = "Validation error",
        ErrorDetail = message,
        ValidationErrors = new Dictionary<string, string[]> { [field] = [message] }
    };

    public static AlertServiceResult<T> NotFound(string title, string detail) => new()
    {
        Succeeded = false,
        StatusCode = StatusCodes.Status404NotFound,
        ErrorTitle = title,
        ErrorDetail = detail
    };

    public static AlertServiceResult<T> Conflict(string title, string detail) => new()
    {
        Succeeded = false,
        StatusCode = StatusCodes.Status409Conflict,
        ErrorTitle = title,
        ErrorDetail = detail
    };

    public static AlertServiceResult<T> Forbidden(string title, string detail) => new()
    {
        Succeeded = false,
        StatusCode = StatusCodes.Status403Forbidden,
        ErrorTitle = title,
        ErrorDetail = detail
    };
}

public sealed record NotificationAccessScope(
    Guid UserId,
    IReadOnlyCollection<UserRole> AllowedRoles,
    UserRole? RequestedRole = null,
    bool RequireExplicitUserMatch = false);

public interface IAlertService
{
    Task<PagedResponse<AlertSummaryItemResponse>> GetAlertsAsync(AlertQueryParameters query, CancellationToken ct = default);
    Task<PagedResponse<AlertSummaryItemResponse>> GetAlertsAsync(AlertQueryParameters query, bool excludeAdminOnly, CancellationToken ct = default) =>
        GetAlertsAsync(query, ct);
    Task<AlertServiceResult<AlertDetailResponse>> GetAlertByIdAsync(Guid id, CancellationToken ct = default);
    Task<AlertServiceResult<AlertDetailResponse>> GetAlertByIdAsync(Guid id, bool excludeAdminOnly, CancellationToken ct = default) =>
        GetAlertByIdAsync(id, ct);
    Task<AlertSummaryResponse> GetSummaryAsync(UserRole? role = null, CancellationToken ct = default);
    Task<AlertSummaryResponse> GetSummaryAsync(UserRole? role, bool excludeAdminOnly, CancellationToken ct = default) =>
        GetSummaryAsync(role, ct);

    Task<AlertServiceResult<AlertDetailResponse>> CreateAlertAsync(CreateAlertRequest request, CancellationToken ct = default);
    Task<AlertServiceResult<AlertDetailResponse>> RaiseParcelProcessingFailedAsync(
        Guid? parcelId, string? trackingNumber, string reason, bool isTechnicalFailure, CancellationToken ct = default);
    Task<AlertServiceResult<AlertDetailResponse>> RaiseParcelDimensionDetectionFailedAsync(
        Guid? parcelId, string? trackingNumber, string reason, CancellationToken ct = default);
    Task<AlertServiceResult<AlertDetailResponse>> RaiseParcelDimensionVerificationRequiredAsync(
        Guid parcelId, string trackingNumber, string reason, CancellationToken ct = default);
    Task ResolveActiveAlertByDedupeKeyAsync(string dedupeKey, string resolutionNotes, CancellationToken ct = default);
    Task SyncTruckCapacityAlertAsync(string truckCode, CancellationToken ct = default);
    Task<AlertServiceResult<AlertDetailResponse>> AcknowledgeAsync(Guid id, AlertActionRequest request, CancellationToken ct = default);
    Task<AlertServiceResult<AlertDetailResponse>> AssignAsync(Guid id, AssignAlertRequest request, CancellationToken ct = default);
    Task<AlertServiceResult<AlertDetailResponse>> ReassignAsync(Guid id, AssignAlertRequest request, CancellationToken ct = default);
    Task<AlertServiceResult<AlertDetailResponse>> StartAsync(Guid id, AlertActionRequest request, CancellationToken ct = default);
    Task<AlertServiceResult<AlertDetailResponse>> ResolveAsync(Guid id, ResolveAlertRequest request, CancellationToken ct = default);
    Task<AlertServiceResult<AlertDetailResponse>> DismissAsync(Guid id, DismissAlertRequest request, CancellationToken ct = default);
    Task<AlertServiceResult<AlertDetailResponse>> EscalateAsync(Guid id, EscalateAlertRequest request, CancellationToken ct = default);

    Task<AlertServiceResult<List<AlertActivityHistoryResponse>>> GetHistoryAsync(Guid alertId, CancellationToken ct = default);
    Task<AlertServiceResult<List<AlertActivityHistoryResponse>>> GetHistoryAsync(Guid alertId, bool excludeAdminOnly, CancellationToken ct = default) =>
        GetHistoryAsync(alertId, ct);

    Task<PagedResponse<AlertNotificationResponse>> GetNotificationsAsync(NotificationQueryParameters query, CancellationToken ct = default);
    Task<UnreadCountResponse> GetUnreadCountAsync(UserRole? role = null, CancellationToken ct = default);
    Task<AlertServiceResult<AlertNotificationResponse>> MarkNotificationReadAsync(Guid id, CancellationToken ct = default);
    Task<MarkAllReadResponse> MarkAllNotificationsReadAsync(UserRole? role = null, CancellationToken ct = default);

    Task<PagedResponse<AlertNotificationResponse>> GetNotificationsForUserAsync(
        NotificationAccessScope scope, NotificationQueryParameters query, CancellationToken ct = default);
    Task<UnreadCountResponse> GetUnreadCountForUserAsync(
        NotificationAccessScope scope, CancellationToken ct = default);
    Task<AlertServiceResult<AlertNotificationResponse>> MarkNotificationReadForUserAsync(
        Guid id, NotificationAccessScope scope, CancellationToken ct = default);
    Task<MarkAllReadResponse> MarkAllNotificationsReadForUserAsync(
        NotificationAccessScope scope, CancellationToken ct = default);
}
