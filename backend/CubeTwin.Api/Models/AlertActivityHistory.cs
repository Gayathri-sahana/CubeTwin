namespace CubeTwin.Api.Models;

// Immutable audit log entry for every lifecycle action taken on an alert.
public class AlertActivityHistory
{
    public Guid Id { get; set; }
    public Guid AlertId { get; set; }
    public AlertAction Action { get; set; }
    public AlertStatus? FromStatus { get; set; }
    public AlertStatus ToStatus { get; set; }

    // Nullable user identity reserved for future authentication integration.
    public UserRole? ActorRole { get; set; }
    public Guid? ActorUserId { get; set; }
    public string? ActorDisplayName { get; set; }

    public UserRole? TargetRole { get; set; }
    public Guid? TargetUserId { get; set; }
    public string? Notes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Alert Alert { get; set; } = null!;
}
