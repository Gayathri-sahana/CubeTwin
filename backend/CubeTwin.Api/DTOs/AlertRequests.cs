using System.ComponentModel.DataAnnotations;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

// Request body for POST /api/alerts
public class CreateAlertRequest
{
    [Required(ErrorMessage = "Category is required (Parcel, Truck, Route, Vision, System).")]
    public AlertCategory? Category { get; set; }

    [Required(ErrorMessage = "AlertType is required.")]
    public AlertType? AlertType { get; set; }

    [Required(ErrorMessage = "Severity is required (Critical, High, Medium, Low).")]
    public AlertSeverity? Severity { get; set; }

    [Required, StringLength(150)]
    public string Title { get; set; } = string.Empty;

    [Required, StringLength(1000)]
    public string Message { get; set; } = string.Empty;

    [StringLength(200)]
    public string? DedupeKey { get; set; }

    // Optional references to operational entities
    public Guid? ParcelId { get; set; }
    public Guid? TruckId { get; set; }
    public Guid? RouteId { get; set; }
    public Guid? RouteStopId { get; set; }

    // Optional explicit recipient roles; when omitted, sensible defaults are applied per AlertType.
    public List<UserRole>? RecipientRoles { get; set; }

    // Set true for technical/system-related ParcelProcessingFailed alerts so SystemAdministrator is also notified.
    public bool IsTechnicalFailure { get; set; }

    // Temporary development/testing actor context (nullable userId reserved for future auth).
    public UserRole? ActorRole { get; set; }
    public Guid? ActorUserId { get; set; }

    [StringLength(100)]
    public string? ActorDisplayName { get; set; }
}

// Request body for POST /api/alerts/{id}/acknowledge and /start
public class AlertActionRequest
{
    public UserRole? ActorRole { get; set; }
    public Guid? ActorUserId { get; set; }

    [StringLength(100)]
    public string? ActorDisplayName { get; set; }

    [StringLength(1000)]
    public string? Notes { get; set; }
}

// Request body for POST /api/alerts/{id}/assign and /reassign
public class AssignAlertRequest
{
    [Required(ErrorMessage = "AssignedToRole is required.")]
    public UserRole? AssignedToRole { get; set; }

    public Guid? AssignedToUserId { get; set; }

    [StringLength(100)]
    public string? AssignedToDisplayName { get; set; }

    public UserRole? ActorRole { get; set; }
    public Guid? ActorUserId { get; set; }

    [StringLength(100)]
    public string? ActorDisplayName { get; set; }

    [StringLength(1000)]
    public string? Notes { get; set; }
}

// Request body for POST /api/alerts/{id}/resolve
public class ResolveAlertRequest
{
    [Required(ErrorMessage = "ResolutionNotes is required.")]
    [StringLength(1000)]
    public string ResolutionNotes { get; set; } = string.Empty;

    public UserRole? ActorRole { get; set; }
    public Guid? ActorUserId { get; set; }

    [StringLength(100)]
    public string? ActorDisplayName { get; set; }
}

// Request body for POST /api/alerts/{id}/dismiss
public class DismissAlertRequest
{
    [Required(ErrorMessage = "DismissalReason is required.")]
    [StringLength(1000)]
    public string DismissalReason { get; set; } = string.Empty;

    public UserRole? ActorRole { get; set; }
    public Guid? ActorUserId { get; set; }

    [StringLength(100)]
    public string? ActorDisplayName { get; set; }
}

// Service request for recording alert escalation
public class EscalateAlertRequest
{
    public UserRole? EscalateToRole { get; set; }

    public UserRole? ActorRole { get; set; }
    public Guid? ActorUserId { get; set; }

    [StringLength(100)]
    public string? ActorDisplayName { get; set; }

    [StringLength(1000)]
    public string? Notes { get; set; }
}

// Query parameters for GET /api/alerts
public class AlertQueryParameters
{
    public AlertCategory? Category { get; set; }
    public AlertType? AlertType { get; set; }
    public AlertSeverity? Severity { get; set; }
    public AlertStatus? Status { get; set; }
    public UserRole? RecipientRole { get; set; }
    public UserRole? AssignedToRole { get; set; }
    public Guid? ParcelId { get; set; }
    public Guid? TruckId { get; set; }
    public Guid? RouteId { get; set; }
    public bool? ActiveOnly { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

// Query parameters for GET /api/notifications
public class NotificationQueryParameters
{
    public UserRole? Role { get; set; }
    public bool? UnreadOnly { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}
