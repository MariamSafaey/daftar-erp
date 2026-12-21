using System.Text;
using Erp.Application.Common.IntegrationEvents;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Erp.Infrastructure.Messaging;

/// <summary>
/// Consumes integration events from a durable queue bound to the topic exchange. Failures are retried
/// three times through the queue, then parked in the dead-letter queue instead of being lost or looping.
/// </summary>
public class RabbitMqConsumerService : BackgroundService
{
    private const string QueueName = "erp.notifications";
    private const string DeadLetterQueue = "erp.notifications.dlq";
    private const int MaxRetries = 3;

    private static readonly string[] Bindings =
    {
        RoutingKeys.OrderCreated, RoutingKeys.OrderStatusChanged, RoutingKeys.PaymentCompleted,
        RoutingKeys.PaymentRefunded, RoutingKeys.StockLow, RoutingKeys.ApprovalRequested,
        RoutingKeys.ApprovalDecided, RoutingKeys.UserLocked
    };

    private readonly RabbitMqOptions _options;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<RabbitMqConsumerService> _logger;

    public RabbitMqConsumerService(
        IOptions<RabbitMqOptions> options, IServiceScopeFactory scopes, ILogger<RabbitMqConsumerService> logger)
    {
        _options = options.Value;
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("RabbitMQ consumer disabled by configuration");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "RabbitMQ consumer could not start; retrying in 30 seconds");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        var factory = new ConnectionFactory
        {
            HostName = _options.HostName,
            Port = _options.Port,
            UserName = _options.UserName,
            Password = _options.Password,
            VirtualHost = _options.VirtualHost,
            DispatchConsumersAsync = true,
            AutomaticRecoveryEnabled = true
        };

        using var connection = factory.CreateConnection("erp-consumer");
        using var channel = connection.CreateModel();

        DeclareTopology(channel);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.Received += async (_, args) =>
        {
            try
            {
                await HandleAsync(channel, args, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error while consuming a message");
            }
        };

        channel.BasicConsume(QueueName, autoAck: false, consumer: consumer);
        _logger.LogInformation("RabbitMQ consumer listening on {Queue}", QueueName);

        await Task.Delay(Timeout.Infinite, ct);
    }

    private void DeclareTopology(IModel channel)
    {
        channel.ExchangeDeclare(_options.Exchange, ExchangeType.Topic, durable: true, autoDelete: false);

        channel.QueueDeclare(DeadLetterQueue, durable: true, exclusive: false, autoDelete: false);

        channel.QueueDeclare(QueueName, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object>
            {
                ["x-dead-letter-exchange"] = string.Empty,
                ["x-dead-letter-routing-key"] = DeadLetterQueue
            });

        foreach (var binding in Bindings)
            channel.QueueBind(QueueName, _options.Exchange, binding);
    }

    private async Task HandleAsync(IModel channel, BasicDeliverEventArgs args, CancellationToken ct)
    {
        // The routing key, not the CLR type name: IntegrationEventProcessor switches on RoutingKeys, so
        // dispatching on the type name silently matched no handler and every event was recorded as
        // processed without its side effect. The in-process dispatcher passes the routing key too, so both
        // transports behave the same.
        var eventName = args.RoutingKey;
        var payload = Encoding.UTF8.GetString(args.Body.ToArray());

        try
        {
            using var scope = _scopes.CreateScope();
            var processor = scope.ServiceProvider.GetRequiredService<IIntegrationEventProcessor>();
            await processor.ProcessAsync(eventName, payload, ct);

            channel.BasicAck(args.DeliveryTag, multiple: false);
        }
        catch (Exception ex)
        {
            var attempt = ReadRetryCount(args.BasicProperties);

            if (attempt < MaxRetries)
            {
                _logger.LogWarning(ex, "Event {Event} failed on attempt {Attempt}; requeueing", eventName, attempt + 1);
                Republish(channel, args, attempt + 1);
            }
            else
            {
                _logger.LogError(ex, "Event {Event} failed {Attempts} times; moving to {Queue}", eventName, attempt + 1, DeadLetterQueue);
                channel.BasicPublish(string.Empty, DeadLetterQueue, args.BasicProperties, args.Body);
            }

            channel.BasicAck(args.DeliveryTag, multiple: false);
        }
    }

    private void Republish(IModel channel, BasicDeliverEventArgs args, int attempt)
    {
        var properties = args.BasicProperties;
        properties.Headers ??= new Dictionary<string, object>();
        properties.Headers["x-retry"] = attempt;

        channel.BasicPublish(string.Empty, QueueName, properties, args.Body);
    }

    private static int ReadRetryCount(IBasicProperties? properties)
    {
        if (properties?.Headers is null || !properties.Headers.TryGetValue("x-retry", out var value)) return 0;

        return value switch
        {
            int number => number,
            byte[] bytes when int.TryParse(Encoding.UTF8.GetString(bytes), out var parsed) => parsed,
            long longValue => (int)longValue,
            _ => 0
        };
    }
}
