using CubeTwin.Api.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace CubeTwin.Api.Services;

public record ControlTowerUpdateEvent(
    string EventType,
    string EntityType,
    Guid EntityId,
    string Message,
    DateTime OccurredAtUtc);

public interface IControlTowerNotificationService
{
    Task PublishAsync(ControlTowerUpdateEvent update, CancellationToken ct = default);
    Task PublishToGroupAsync(string groupName, ControlTowerUpdateEvent update, CancellationToken ct = default) =>
        PublishAsync(update, ct);
}

public class ControlTowerNotificationService : IControlTowerNotificationService
{
    public const string EventName = "OperationalUpdate";

    private readonly IHubContext<ControlTowerHub> _hubContext;
    private readonly ILogger<ControlTowerNotificationService> _logger;

    public ControlTowerNotificationService(
        IHubContext<ControlTowerHub> hubContext,
        ILogger<ControlTowerNotificationService> logger)
    {
        _hubContext = hubContext;
        _logger = logger;
    }

    public Task PublishAsync(ControlTowerUpdateEvent update, CancellationToken ct = default) =>
        PublishToGroupAsync(ControlTowerHub.OperationsAllGroup, update, ct);

    public async Task PublishToGroupAsync(string groupName, ControlTowerUpdateEvent update, CancellationToken ct = default)
    {
        try
        {
            await _hubContext.Clients
                .Group(groupName)
                .SendAsync(EventName, update, ct);
        }
        catch (Exception ex)
        {
            // Never allow notification delivery failures to break core operational persistence.
            _logger.LogWarning(
                ex,
                "Failed to broadcast Control Tower update {EventType} for {EntityType} {EntityId} to group {GroupName}",
                update.EventType,
                update.EntityType,
                update.EntityId,
                groupName);
        }
    }
}
