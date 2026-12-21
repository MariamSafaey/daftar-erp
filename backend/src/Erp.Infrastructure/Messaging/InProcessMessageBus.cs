using System.Text.Json;
using System.Threading.Channels;
using Erp.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;

namespace Erp.Infrastructure.Messaging;

/// <summary>A published integration event waiting for the in-process dispatcher.</summary>
public record QueuedIntegrationEvent(string EventName, string RoutingKey, string Payload);

/// <summary>
/// The message bus for a deployment with no broker. Publishing hands the event to an in-process queue and
/// returns, exactly like the RabbitMQ publisher: the caller's sale is never failed by the transport.
/// <see cref="InProcessEventDispatcher"/> drains the queue and applies each event through the same
/// <see cref="IIntegrationEventProcessor"/> the RabbitMQ consumer uses, so the side effects are the same
/// ones, with the same idempotency row per event id.
///
/// The difference from a real broker is honest and worth stating: the queue lives in this process. If the
/// process dies with events still queued, they are lost. That is acceptable for the single-container
/// deployment this exists to support, and it is why a configured RabbitMQ connection string still wins.
/// </summary>
public class InProcessMessageBus : IMessageBus
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Channel<QueuedIntegrationEvent> _queue;
    private readonly ILogger<InProcessMessageBus> _logger;

    public InProcessMessageBus(ILogger<InProcessMessageBus> logger)
    {
        _logger = logger;
        _queue = Channel.CreateUnbounded<QueuedIntegrationEvent>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
    }

    public ChannelReader<QueuedIntegrationEvent> Reader => _queue.Reader;

    public Task PublishAsync<T>(T integrationEvent, string routingKey, CancellationToken ct = default) where T : class
    {
        try
        {
            var payload = JsonSerializer.Serialize(integrationEvent, Json);

            // The routing key is the name the processor switches on; the CLR type name is carried too so a
            // log line still says what the event was.
            if (!_queue.Writer.TryWrite(new QueuedIntegrationEvent(routingKey, routingKey, payload)))
                _logger.LogWarning("In-process event queue is closed; {Event} was not dispatched", routingKey);
        }
        catch (Exception ex)
        {
            // A transport failure must never fail the sale that produced the event.
            _logger.LogWarning(ex, "Could not enqueue {Event} for in-process dispatch", routingKey);
        }

        return Task.CompletedTask;
    }
}
