using Microsoft.AspNetCore.Mvc;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class NotificationsController : ControllerBase
{
    private readonly IAlertService _alerts;

    public NotificationsController(IAlertService alerts)
    {
        _alerts = alerts;
    }

    // GET /api/notifications
    [HttpGet]
    public async Task<ActionResult<PagedResponse<AlertNotificationResponse>>> GetAll(
        [FromQuery] NotificationQueryParameters query, CancellationToken ct)
    {
        return await _alerts.GetNotificationsAsync(query, ct);
    }

    // GET /api/notifications/unread-count
    [HttpGet("unread-count")]
    public async Task<ActionResult<UnreadCountResponse>> GetUnreadCount(
        [FromQuery] UserRole? role, CancellationToken ct)
    {
        return await _alerts.GetUnreadCountAsync(role, ct);
    }

    // POST /api/notifications/{id}/read
    [HttpPost("{id:guid}/read")]
    public async Task<ActionResult<AlertNotificationResponse>> MarkRead(Guid id, CancellationToken ct)
    {
        var result = await _alerts.MarkNotificationReadAsync(id, ct);
        if (!result.Succeeded)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = result.ErrorTitle ?? "Notification not found",
                Detail = result.ErrorDetail
            });
        }

        return Ok(result.Data);
    }

    // POST /api/notifications/read-all
    [HttpPost("read-all")]
    public async Task<ActionResult<MarkAllReadResponse>> MarkAllRead(
        [FromQuery] UserRole? role, CancellationToken ct)
    {
        return await _alerts.MarkAllNotificationsReadAsync(role, ct);
    }
}
