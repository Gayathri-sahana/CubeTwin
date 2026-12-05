using Microsoft.AspNetCore.SignalR;

namespace CubeTwin.Api.Hubs;

/// <summary>
/// Read-only SignalR hub for broadcasting Control Tower operational update notifications.
/// Clients receive update events and fetch fresh state via REST endpoints.
/// </summary>
public class ControlTowerHub : Hub
{
}
