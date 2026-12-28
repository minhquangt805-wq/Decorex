using System.Collections.Concurrent;
using System.Security.Claims;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Shared.Hubs;

/// <summary>
/// Tracks live SignalR circuits in-process so session/account revocation aborts active sockets immediately
/// (preventing any post-revoke private message delivery on already-open connections).
/// Multi-node production deployments require pairing this with a Redis backplane + revocation pub/sub channel.
/// </summary>
public sealed class ActiveHubConnectionRegistry
{
    private sealed record ConnectionEntry(string UserId, Guid SessionId, HubCallerContext Context);

    private readonly ConcurrentDictionary<string, ConnectionEntry> _connections = new(StringComparer.Ordinal);

    /// <summary>
    /// Optional test-only synchronization hook invoked between initial validation and registry insertion
    /// to deterministically test handshake-vs-revoke linearization without sleeps.
    /// </summary>
    public Func<CancellationToken, Task>? OnBeforeRegisterTestHook { get; set; }

    public void Register(string connectionId, string userId, Guid sessionId, HubCallerContext context)
    {
        _connections[connectionId] = new ConnectionEntry(userId, sessionId, context);
    }

    public void Unregister(string connectionId)
    {
        _connections.TryRemove(connectionId, out _);
    }

    public void AbortSession(string userId, Guid sessionId)
    {
        foreach (var kvp in _connections)
        {
            if (string.Equals(kvp.Value.UserId, userId, StringComparison.Ordinal) && kvp.Value.SessionId == sessionId)
            {
                if (_connections.TryRemove(kvp.Key, out var entry))
                {
                    try { entry.Context.Abort(); } catch { /* connection already closing */ }
                }
            }
        }
    }

    public void AbortUser(string userId)
    {
        foreach (var kvp in _connections)
        {
            if (string.Equals(kvp.Value.UserId, userId, StringComparison.Ordinal))
            {
                if (_connections.TryRemove(kvp.Key, out var entry))
                {
                    try { entry.Context.Abort(); } catch { /* connection already closing */ }
                }
            }
        }
    }
}

/// <summary>
/// Realtime SignalR contract for Next.js frontend:
/// - Connect to /hubs/commerce with Bearer token (?access_token=...) or Auth Cookie
/// - Fail-closed: requires valid userId, active user, matching SecurityStamp, AND mandatory active UserSession (sid)
/// - Registers active circuit in ActiveHubConnectionRegistry for immediate abort on revocation/logout/lock/password change
/// - Re-validates session on hub method invocations (JoinCustomRequestGroup / JoinSupportConversationGroup)
/// - Enforces strict Customer-owner or Seller isolation (Owner blocked from private commerce rooms)
/// </summary>
[Authorize]
public sealed class CommerceHub : Hub
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ActiveHubConnectionRegistry _registry;

    public CommerceHub(
        AppDbContext db,
        UserManager<ApplicationUser> userManager,
        ActiveHubConnectionRegistry registry)
    {
        _db = db;
        _userManager = userManager;
        _registry = registry;
    }

    public override async Task OnConnectedAsync()
    {
        var validated = await ValidateActiveSessionAsync();
        if (validated is null)
        {
            Context.Abort();
            return;
        }

        if (_registry.OnBeforeRegisterTestHook is not null)
        {
            await _registry.OnBeforeRegisterTestHook(Context.ConnectionAborted);
        }

        _registry.Register(Context.ConnectionId, validated.Value.UserId, validated.Value.SessionId, Context);
        await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{validated.Value.UserId}");

        // Wave 3D: Post-registration & post-join linearized recheck!
        // If session/account revocation landed between initial validation and Register/GroupJoin,
        // abort immediately and remove from group so ZERO private messages can leak.
        var postJoinValid = await ValidateActiveSessionAsync();
        if (postJoinValid is null)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"user:{validated.Value.UserId}");
            _registry.Unregister(Context.ConnectionId);
            Context.Abort();
            return;
        }

        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _registry.Unregister(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    public async Task JoinCustomRequestGroup(Guid customRequestId)
    {
        var validated = await ValidateActiveSessionAsync();
        if (validated is null)
        {
            _registry.Unregister(Context.ConnectionId);
            Context.Abort();
            throw new HubException("SESSION_REVOKED: Your session is no longer active.");
        }

        var userId = validated.Value.UserId;
        var isSeller = Context.User?.IsInRole(AppRoles.Seller) == true;
        var isOwningCustomer = await _db.CustomDesignRequests.AnyAsync(r => r.Id == customRequestId && r.CustomerId == userId);

        if (!isSeller && !isOwningCustomer)
        {
            throw new HubException("FORBIDDEN: You are not authorized to join this private custom design thread.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, $"custom:{customRequestId}");
    }

    public async Task JoinSupportConversationGroup(Guid conversationId)
    {
        var validated = await ValidateActiveSessionAsync();
        if (validated is null)
        {
            _registry.Unregister(Context.ConnectionId);
            Context.Abort();
            throw new HubException("SESSION_REVOKED: Your session is no longer active.");
        }

        var userId = validated.Value.UserId;
        var isSeller = Context.User?.IsInRole(AppRoles.Seller) == true;
        var isOwningCustomer = await _db.SupportConversations.AnyAsync(c => c.Id == conversationId && c.CustomerId == userId);

        if (!isSeller && !isOwningCustomer)
        {
            throw new HubException("FORBIDDEN: You are not authorized to join this private support conversation.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, $"support:{conversationId}");
    }

    private async Task<(string UserId, Guid SessionId)?> ValidateActiveSessionAsync()
    {
        var userId = Context.UserIdentifier;
        var tokenStamp = Context.User?.FindFirstValue("security_stamp");
        var sidRaw = Context.User?.FindFirstValue("sid");
        if (string.IsNullOrWhiteSpace(userId) ||
            string.IsNullOrWhiteSpace(tokenStamp) ||
            string.IsNullOrWhiteSpace(sidRaw) ||
            !Guid.TryParse(sidRaw, out var sid))
        {
            return null;
        }

        var user = await _userManager.FindByIdAsync(userId);
        if (user is null || !user.IsActive || !string.Equals(user.SecurityStamp, tokenStamp, StringComparison.Ordinal))
        {
            return null;
        }

        var sessionActive = await _db.UserSessions.AnyAsync(
            s => s.Id == sid && s.UserId == userId && !s.IsRevoked && s.ExpiresAtUtc > DateTimeOffset.UtcNow);
        if (!sessionActive)
        {
            return null;
        }

        return (userId, sid);
    }
}
