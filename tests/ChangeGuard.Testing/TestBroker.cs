using System.Net;
using System.Net.Sockets;
using RabbitMQ.Client;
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

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    private static int FindFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
