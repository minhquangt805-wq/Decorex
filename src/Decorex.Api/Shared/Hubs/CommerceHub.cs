using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Decorex.Api.Shared.Hubs;

/// <summary>
/// Realtime SignalR contract for Next.js frontend:
/// - Connect to /hubs/commerce with Bearer token (?access_token=...) or Auth Cookie
/// - Automatically joins user-scoped group `user:{userId}`
/// - Clients can join authorized custom request threads via JoinCustomRequestGroup(requestId)
/// - Server pushes events: "NotificationReceived", "CustomMessageReceived", "OrderStatusChanged"
/// </summary>
[Authorize]
public sealed class CommerceHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        var userId = Context.UserIdentifier;
        if (!string.IsNullOrWhiteSpace(userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{userId}");
        }
        await base.OnConnectedAsync();
    }

    public async Task JoinCustomRequestGroup(Guid customRequestId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"custom:{customRequestId}");
    }
}
