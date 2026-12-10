using CubeTwin.Api.Models.Auth;

namespace CubeTwin.Api.Models;

/// <summary>
/// Per-user read receipt for an <see cref="AlertNotification"/> so role-wide notifications
/// track read state independently for each authenticated user without mutating the shared row.
/// </summary>
public class AlertNotificationRead
{
    public Guid AlertNotificationId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset ReadAt { get; set; } = DateTimeOffset.UtcNow;

    public AlertNotification AlertNotification { get; set; } = null!;
    public ApplicationUser User { get; set; } = null!;
}
