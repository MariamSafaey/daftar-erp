using System.Text.Json;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Erp.Infrastructure.Messaging;

/// <summary>
/// Publishes integration events to a durable topic exchange. Publishing never throws into the caller:
/// a broker outage delays side effects, it does not fail the sale that produced them.
/// </summary>
public class RabbitMqMessageBus : IMessageBus, IDisposable
{
    private readonly RabbitMqOptions _options;
    private readonly ILogger<RabbitMqMessageBus> _logger;
    private readonly Lazy<IConnection?> _connection;
    private readonly object _channelLock = new();
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private IModel? _channel;

    public RabbitMqMessageBus(IOptions<RabbitMqOptions> options, ILogger<RabbitMqMessageBus> logger)
    {
        _options = options.Value;
        _logger = logger;

        _connection = new Lazy<IConnection?>(() =>
        {
            if (!_options.Enabled)
            {
                _logger.LogInformation("RabbitMQ disabled by configuration; integration events are not published");
                return null;
            }

            try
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

                var connection = factory.CreateConnection("erp-api");
                _logger.LogInformation("Connected to RabbitMQ at {Host}:{Port}", _options.HostName, _options.Port);
                return connection;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "RabbitMQ unreachable at {Host}:{Port}; events will not be published",
                    _options.HostName, _options.Port);
                return null;
            }
        });
    }

    public Task PublishAsync<T>(T integrationEvent, string routingKey, CancellationToken ct = default) where T : class
    {
        if (!_options.Enabled) return Task.CompletedTask;

        var connection = _connection.Value;
        if (connection is null) return Task.CompletedTask;

        try
        {
            var channel = GetChannel(connection);
            var body = JsonSerializer.SerializeToUtf8Bytes(integrationEvent, _json);

            var properties = channel.CreateBasicProperties();
            properties.Persistent = true;
            properties.ContentType = "application/json";
            properties.MessageId = Guid.NewGuid().ToString("N");
            properties.Type = typeof(T).Name;
            properties.Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

            lock (_channelLock)
            {
                channel.BasicPublish(_options.Exchange, routingKey, properties, body);
            }

            _logger.LogDebug("Published {Event} with routing key {RoutingKey}", typeof(T).Name, routingKey);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not publish {Event} to RabbitMQ; the request continues", typeof(T).Name);
        }

        return Task.CompletedTask;
    }

    private IModel GetChannel(IConnection connection)
    {
        lock (_channelLock)
        {
            if (_channel is { IsOpen: true }) return _channel;

            _channel?.Dispose();
            _channel = connection.CreateModel();
            _channel.ExchangeDeclare(_options.Exchange, ExchangeType.Topic, durable: true, autoDelete: false);
            return _channel;
        }
    }

    public void Dispose()
    {
        _channel?.Dispose();
        if (_connection.IsValueCreated) _connection.Value?.Dispose();
    }
}
