namespace CubeTwin.Api.Models;

// Intended recipient roles for an alert.
public class AlertRoleRecipient
{
    public Guid Id { get; set; }
    public Guid AlertId { get; set; }
    public UserRole Role { get; set; }
    public DateTimeOffset AssignedAt { get; set; }

    public Alert Alert { get; set; } = null!;
}
