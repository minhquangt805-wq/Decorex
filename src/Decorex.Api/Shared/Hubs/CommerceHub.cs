using Decorex.Api.Data;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Shared.Hubs;

/// <summary>
/// Realtime SignalR contract for Next.js frontend:
/// - Connect to /hubs/commerce with Bearer token (?access_token=...) or Auth Cookie
/// - Automatically joins user-scoped group `user:{userId}`
/// - JoinCustomRequestGroup enforces server-side resource ownership (Customer owner or Seller only)
/// </summary>
[Authorize]
public sealed class CommerceHub : Hub
{
    private readonly AppDbContext _db;

    public CommerceHub(AppDbContext db) => _db = db;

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
        var userId = Context.UserIdentifier;
        var isSeller = Context.User?.IsInRole(AppRoles.Seller) == true;
        var isOwningCustomer = !string.IsNullOrWhiteSpace(userId) &&
            await _db.CustomDesignRequests.AnyAsync(r => r.Id == customRequestId && r.CustomerId == userId);

        if (!isSeller && !isOwningCustomer)
        {
            throw new HubException("FORBIDDEN: You are not authorized to join this private custom design thread.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, $"custom:{customRequestId}");
    }
}
