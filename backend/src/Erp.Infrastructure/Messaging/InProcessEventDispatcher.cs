using Erp.Application.Common.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Erp.Infrastructure.Messaging;

/// <summary>
/// Drains the in-process queue and applies each event through <see cref="IIntegrationEventProcessor"/>,
/// in its own scope, the way the RabbitMQ consumer does. A failing event is logged and dropped rather
/// than retried forever: there is no dead-letter queue here, and a poison event must not stall the queue.
/// </summary>
public class InProcessEventDispatcher : BackgroundService
{
    private readonly InProcessMessageBus _bus;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<InProcessEventDispatcher> _logger;

    public InProcessEventDispatcher(
        InProcessMessageBus bus, IServiceScopeFactory scopes, ILogger<InProcessEventDispatcher> logger)
    {
        _bus = bus;
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("In-process event dispatcher started (no broker configured)");

        try
        {
            await foreach (var queued in _bus.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var processor = scope.ServiceProvider.GetRequiredService<IIntegrationEventProcessor>();
                    await processor.ProcessAsync(queued.EventName, queued.Payload, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "In-process dispatch of {Event} failed", queued.EventName);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }
}
