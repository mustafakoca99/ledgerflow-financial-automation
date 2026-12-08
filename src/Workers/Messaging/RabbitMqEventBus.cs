using System.Text;
using LedgerFlow.Shared.Contracts;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace LedgerFlow.Workers.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";
    public bool Enabled { get; set; }
    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string ExchangeName { get; set; } = "ledgerflow.events";
}

/// <summary>
/// Publishes integration events to RabbitMQ topic exchange when enabled,
/// with graceful fallback to structured local dispatch when running without a broker.
/// </summary>
public sealed class RabbitMqEventBus(
    RabbitMqOptions options,
    ILogger<RabbitMqEventBus> logger) : IEventBus, IAsyncDisposable
{
    private IConnection? _connection;
    private IChannel? _channel;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task PublishAsync(string eventType, string payloadJson, string? correlationId = null, CancellationToken ct = default)
    {
        if (!options.Enabled)
        {
            logger.LogInformation(
                "[EventBus:InProcess] Published {EventType} | CorrelationId={CorrelationId} | Payload={Payload}",
                eventType,
                correlationId ?? "-",
                payloadJson);
            return;
        }

        await _lock.WaitAsync(ct);
        try
        {
            if (_connection is null || !_connection.IsOpen)
            {
                var factory = new ConnectionFactory
                {
                    HostName = options.HostName,
                    Port = options.Port,
                    UserName = options.UserName,
                    Password = options.Password
                };
                _connection = await factory.CreateConnectionAsync(ct);
                _channel = await _connection.CreateChannelAsync(cancellationToken: ct);
                await _channel.ExchangeDeclareAsync(
                    exchange: options.ExchangeName,
                    type: ExchangeType.Topic,
                    durable: true,
                    autoDelete: false,
                    cancellationToken: ct);
            }

            var body = Encoding.UTF8.GetBytes(payloadJson);
            var props = new BasicProperties
            {
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Persistent,
                CorrelationId = correlationId ?? Guid.NewGuid().ToString("N"),
                Type = eventType,
                Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            };

            await _channel!.BasicPublishAsync(
                exchange: options.ExchangeName,
                routingKey: eventType,
                mandatory: false,
                basicProperties: props,
                body: body,
                cancellationToken: ct);

            logger.LogInformation(
                "[EventBus:RabbitMQ] Published {EventType} to exchange {Exchange} | CorrelationId={CorrelationId}",
                eventType,
                options.ExchangeName,
                props.CorrelationId);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null)
            await _channel.DisposeAsync();
        if (_connection is not null)
            await _connection.DisposeAsync();
        _lock.Dispose();
    }
}
