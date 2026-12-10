namespace CubeTwin.Api.Models;

// Database entity for an operational alert in CubeTwin.
public class Alert
{
    public Guid Id { get; set; }
    public string AlertCode { get; set; } = string.Empty; // e.g. ALT-20261204-A1B2 (unique)
    public AlertCategory Category { get; set; }
    public AlertType AlertType { get; set; }
    public AlertSeverity Severity { get; set; }
    public AlertStatus Status { get; set; } = AlertStatus.New;

    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    // Optional key preventing duplicate active alerts (New, Acknowledged, Assigned, InProgress).
    public string? DedupeKey { get; set; }

    // Optional references to operational records (ON DELETE SET NULL) + historical snapshots.
    public Guid? ParcelId { get; set; }
    public string? ParcelTrackingNumberSnapshot { get; set; }

    public Guid? TruckId { get; set; }
    public string? TruckCodeSnapshot { get; set; }

    public Guid? RouteId { get; set; }
    public string? RouteCodeSnapshot { get; set; }

    public Guid? RouteStopId { get; set; }
    public string? RouteStopNameSnapshot { get; set; }

    // Assignment and lifecycle metadata (nullable user IDs reserved for future auth).
    public UserRole? AssignedToRole { get; set; }
    public Guid? AssignedToUserId { get; set; }
    public string? AssignedToDisplayName { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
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

    public int EscalationLevel { get; set; }
    public DateTimeOffset? LastEscalatedAt { get; set; }

    // Navigation properties
    public Parcel? Parcel { get; set; }
    public Truck? Truck { get; set; }
    public Route? Route { get; set; }
    public RouteStop? RouteStop { get; set; }

    public List<AlertRoleRecipient> RoleRecipients { get; set; } = new();
    public List<AlertActivityHistory> ActivityHistory { get; set; } = new();
    public List<AlertNotification> Notifications { get; set; } = new();
}
