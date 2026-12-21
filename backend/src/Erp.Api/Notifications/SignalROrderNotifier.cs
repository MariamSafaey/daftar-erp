using Erp.Api.Hubs;
using Erp.Application.Common.Interfaces;
using Microsoft.AspNetCore.SignalR;

namespace Erp.Api.Notifications;

/// <summary>
/// Pushes an order change over the hub the app already holds open for notifications, so an order row and an
/// open order view update from the payload instead of a 45-second poll.
///
/// One group, "orders", holds every connection whose token carries orders.read. That is the whole audience
/// that can see an order at all, and the payload carries the branch id, so a branch-scoped screen can drop
/// what is not its own without asking the server again. Sending per branch would need a branch claim on the
/// token that the identity model does not carry.
/// </summary>
public class SignalROrderNotifier : IOrderRealtimeNotifier
{
    private readonly IHubContext<NotificationHub> _hub;

    public SignalROrderNotifier(IHubContext<NotificationHub> hub) => _hub = hub;

    public Task PublishAsync(OrderRealtimeUpdate update, CancellationToken ct = default) =>
        _hub.Clients.Group(NotificationHub.OrdersGroup).SendAsync("OrderChanged", update, ct);
}
