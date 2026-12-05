namespace CubeTwin.Api.Models;

// Role-targeted notification record generated for alert creation, assignment, or escalation.
public class AlertNotification
{
    public Guid Id { get; set; }
    public Guid AlertId { get; set; }
    public UserRole RecipientRole { get; set; }
    public Guid? RecipientUserId { get; set; } // Reserved for future authentication integration.

    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }

    public Alert Alert { get; set; } = null!;
}
