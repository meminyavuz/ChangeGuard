using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Testcontainers.RabbitMq;

namespace ChangeGuard.Testing;

/// <summary>A real RabbitMQ that can be stopped and started again during a test.</summary>
public sealed class TestBroker : IAsyncDisposable
{
    private readonly RabbitMqContainer _container;

    // The port is fixed so that it stays the same when the broker is restarted.
    public int Port { get; } = FindFreePort();

    public TestBroker() =>
        _container = new RabbitMqBuilder("rabbitmq:4")
            .WithUsername("test")
            .WithPassword("test")
            .WithPortBinding(Port, 5672)
            .Build();

    public Task StartAsync() => _container.StartAsync();

    public Task StopAsync() => _container.StopAsync();

    public Task<IConnection> ConnectAsync() =>
        new ConnectionFactory { Uri = new Uri(_container.GetConnectionString()) }.CreateConnectionAsync();

    /// <summary>Publishes an event as another service would. A string body is sent as it is.</summary>
    public async Task PublishAsync(string type, object body, Guid? id = null, DateTimeOffset? occurredAt = null)
    {
        await using var connection = await ConnectAsync();
        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true));
        await channel.ExchangeDeclareAsync("changeguard.events", ExchangeType.Topic, durable: true);
        var properties = new BasicProperties
        {
            MessageId = (id ?? Guid.NewGuid()).ToString(),
            Timestamp = new AmqpTimestamp((occurredAt ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds()),
            Persistent = true
        };
        var bytes = Encoding.UTF8.GetBytes(body as string ?? JsonSerializer.Serialize(body));
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                // Mandatory: fails until the service has created and bound its queue.
                await channel.BasicPublishAsync("changeguard.events", type, mandatory: true, properties, bytes);
                return;
            }
            catch (PublishException) when (attempt < 100)
            {
                await Task.Delay(100);
            }
        }
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    private static int FindFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
