using Erp.Domain.Entities;

namespace Erp.Application.Common.Interfaces;

/// <summary>Realtime delivery of a notification that has already been persisted.</summary>
public interface INotificationPublisher
{
    Task PublishAsync(Notification notification, CancellationToken ct = default);
}
