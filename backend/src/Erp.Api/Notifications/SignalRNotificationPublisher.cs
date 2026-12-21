using Erp.Application.Common.Approvals;
using Erp.Application.Common.Interfaces;
using Erp.Api.Hubs;
using Erp.Domain.Entities;
using Microsoft.AspNetCore.SignalR;

namespace Erp.Api.Notifications;

/// <summary>Pushes a persisted notification to the user's open connections. The row is the record; this is the fast path.</summary>
public class SignalRNotificationPublisher : INotificationPublisher
{
    private readonly IHubContext<NotificationHub> _hub;

    public SignalRNotificationPublisher(IHubContext<NotificationHub> hub) => _hub = hub;

    public Task PublishAsync(Notification notification, CancellationToken ct = default) =>
        _hub.Clients.Group($"user:{notification.UserId}").SendAsync("ReceiveNotification", new
        {
            notification.Id,
            notification.Title,
            notification.Body,
            Type = notification.Type.ToString(),
            notification.CreatedAt,
            // Same shape as the approval DTO: a code to translate and the facts to place in the sentence.
            // Title and body stay for anything that renders them as text.
            notification.ReasonCode,
            Details = ApprovalDetailsJson.Parse(notification.DetailsJson)
        }, ct);
}
