using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Erp.Api.Hubs;

/// <summary>
/// Realtime channel for notifications. Each connection joins its own user group and one group per
/// role, so a push can target a person or everyone who can approve.
/// </summary>
[Authorize]
public class NotificationHub : Hub
{
    /// <summary>
    /// Everyone who may read an order. Order changes are pushed here instead of to one person, because the
    /// row that changes is on several screens: the list, the order view, the branch board. The payload says
    /// which branch and which order, so a screen keeps what it shows and ignores the rest.
    /// </summary>
    public const string OrdersGroup = "orders";

    public override async Task OnConnectedAsync()
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrEmpty(userId))
            await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{userId}");

        var roles = Context.User?.FindAll(ClaimTypes.Role).Select(c => c.Value) ?? Enumerable.Empty<string>();
        foreach (var role in roles)
            await Groups.AddToGroupAsync(Context.ConnectionId, $"role:{role}");

        // Live order updates go to whoever may read orders, and that is decided by the token's own
        // permission claim - the same claim the HTTP pipeline checks.
        var mayReadOrders = Context.User?.FindAll("permission")
            .Any(c => string.Equals(c.Value, "orders.read", StringComparison.OrdinalIgnoreCase)) ?? false;

        if (mayReadOrders)
            await Groups.AddToGroupAsync(Context.ConnectionId, OrdersGroup);

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrEmpty(userId))
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"user:{userId}");

        await base.OnDisconnectedAsync(exception);
    }
}
