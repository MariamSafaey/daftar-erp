namespace Erp.Application.Common.Interfaces;

public interface IMessageBus
{
    /// <summary>Publishes an integration event. Never throws into the caller: a broker outage must not fail a sale.</summary>
    Task PublishAsync<T>(T integrationEvent, string routingKey, CancellationToken ct = default) where T : class;
}
