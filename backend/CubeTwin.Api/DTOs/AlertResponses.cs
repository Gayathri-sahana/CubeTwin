using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

public class AlertSummaryItemResponse
{
    public Guid Id { get; set; }
    public string AlertCode { get; set; } = string.Empty;
    public AlertCategory Category { get; set; }
    public AlertType AlertType { get; set; }
    public AlertSeverity Severity { get; set; }
    public AlertStatus Status { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? DedupeKey { get; set; }

    public Guid? ParcelId { get; set; }
    public string? ParcelTrackingNumber { get; set; }
    public Guid? TruckId { get; set; }
    public string? TruckCode { get; set; }
    public Guid? RouteId { get; set; }
    public string? RouteCode { get; set; }
    public Guid? RouteStopId { get; set; }
    public string? RouteStopName { get; set; }

    public UserRole? AssignedToRole { get; set; }
    public Guid? AssignedToUserId { get; set; }
    public string? AssignedToDisplayName { get; set; }

    public List<UserRole> RecipientRoles { get; set; } = new();
    public int EscalationLevel { get; set; }
    public DateTimeOffset? LastEscalatedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public class AlertActivityHistoryResponse
{
    public Guid Id { get; set; }
    public Guid AlertId { get; set; }
    public AlertAction Action { get; set; }
    public AlertStatus? FromStatus { get; set; }
    public AlertStatus ToStatus { get; set; }
    public UserRole? ActorRole { get; set; }
    public Guid? ActorUserId { get; set; }
    public string? ActorDisplayName { get; set; }
    public UserRole? TargetRole { get; set; }
    public Guid? TargetUserId { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class AlertDetailResponse : AlertSummaryItemResponse
{
    public Guid? CreatedByUserId { get; set; }
    public UserRole? CreatedByRole { get; set; }

    public DateTimeOffset? AcknowledgedAt { get; set; }
    public Guid? AcknowledgedByUserId { get; set; }
    public UserRole? AcknowledgedByRole { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }
    public Guid? ResolvedByUserId { get; set; }
    public UserRole? ResolvedByRole { get; set; }
    public string? ResolutionNotes { get; set; }

    public DateTimeOffset? DismissedAt { get; set; }
    public Guid? DismissedByUserId { get; set; }
    public UserRole? DismissedByRole { get; set; }
    public string? DismissalReason { get; set; }

    public List<AlertActivityHistoryResponse> ActivityHistory { get; set; } = new();
}

public class AlertSummaryResponse
{
    public int TotalCount { get; set; }
    public int ActiveCount { get; set; }
    public int NewCount { get; set; }
    public int AcknowledgedCount { get; set; }
    public int AssignedCount { get; set; }
    public int InProgressCount { get; set; }
    public int ResolvedCount { get; set; }
    public int DismissedCount { get; set; }

    public int CriticalActiveCount { get; set; }
    public int HighActiveCount { get; set; }
    public int MediumActiveCount { get; set; }
    public int LowActiveCount { get; set; }
}

public class PagedResponse<T>
{
    public List<T> Items { get; set; } = new();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public class AlertNotificationResponse
{
    public Guid Id { get; set; }
    public Guid AlertId { get; set; }
    public string AlertCode { get; set; } = string.Empty;
    public AlertSeverity AlertSeverity { get; set; }
    public AlertStatus AlertStatus { get; set; }
    public UserRole RecipientRole { get; set; }
    public Guid? RecipientUserId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

public class UnreadCountResponse
{
    public UserRole? Role { get; set; }
    public int UnreadCount { get; set; }
}

public class MarkAllReadResponse
{
    public UserRole? Role { get; set; }
    public int UpdatedCount { get; set; }
}
