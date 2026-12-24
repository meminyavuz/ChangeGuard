using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using ChangeGuard.Testing;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Testcontainers.RabbitMq;

namespace ChangeGuard.ApprovalService.IntegrationTests;

public class MessagingApiFactory : ApprovalApiFactory
{
    private static readonly int Port = FindFreePort();

    // The port is fixed so that it stays the same when the broker is restarted.
    public RabbitMqContainer Broker { get; } = new RabbitMqBuilder("rabbitmq:4")
        .WithUsername("test")
        .WithPassword("test")
        .WithPortBinding(Port, 5672)
        .Build();

    protected override int RabbitMqPort => Port;

    public override async Task InitializeAsync()
    {
        await Broker.StartAsync();
        await base.InitializeAsync();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await Broker.DisposeAsync();
    }

    private static int FindFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

public class EventPublishingTests(MessagingApiFactory factory) : IClassFixture<MessagingApiFactory>
{
    private const string Owner = "owner@example.com";
    private const string Queue = "test-queue";

    private record Message(string? Id, string RoutingKey, JsonElement Body);

    private async Task<IConnection> Connect() =>
        await new ConnectionFactory { Uri = new Uri(factory.Broker.GetConnectionString()) }.CreateConnectionAsync();

    private async Task<Message[]> Receive(int count)
    {
        await using var connection = await Connect();
        await using var channel = await connection.CreateChannelAsync();
        var messages = new ConcurrentQueue<Message>();
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, e) =>
        {
            messages.Enqueue(new Message(
                e.BasicProperties.MessageId, e.RoutingKey, JsonSerializer.Deserialize<JsonElement>(e.Body.Span)));
            return Task.CompletedTask;
        };
        await channel.BasicConsumeAsync(Queue, autoAck: true, consumer);

        for (var i = 0; i < 200 && messages.Count < count; i++)
        {
            await Task.Delay(100);
        }

        // Give an unexpected extra message the chance to show up.
        await Task.Delay(1500);
        return [.. messages];
    }

    [Fact]
    public async Task Events_are_published_even_when_the_broker_was_down()
    {
        await using (var connection = await Connect())
        await using (var channel = await connection.CreateChannelAsync())
        {
            await channel.ExchangeDeclareAsync("changeguard.events", ExchangeType.Topic, durable: true);
            await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false);
            await channel.QueueBindAsync(Queue, "changeguard.events", "approval.*");
        }

        var id = factory.Others.AddChangeRequest(Owner, risk: "Low");
        var url = $"/api/change-requests/{id}/approval";
        var owner = factory.CreateClientAs(Owner);
        Assert.Equal(HttpStatusCode.Created, (await owner.PostAsync(url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(url, null)).StatusCode);

        var started = Assert.Single(await Receive(1));
        Assert.Equal("approval.started", started.RoutingKey);
        Assert.True(Guid.TryParse(started.Id, out _));
        Assert.Equal(id, started.Body.GetProperty("changeRequestId").GetGuid());
        Assert.Equal("Drop Fax column", started.Body.GetProperty("title").GetString());
        Assert.Equal("Low", started.Body.GetProperty("risk").GetString());
        Assert.Equal(TestIdentity.UserId(Owner), started.Body.GetProperty("requesterId").GetGuid());
        Assert.Equal(["Finance"], started.Body.GetProperty("affectedTeams").EnumerateArray().Select(t => t.GetString()));

        await factory.Broker.StopAsync();
        var approver = factory.CreateClientAs("approver@example.com", "Approver");
        Assert.Equal(HttpStatusCode.OK, (await approver.PostAsync($"{url}/approve", null)).StatusCode);
        await factory.Broker.StartAsync();

        var completed = Assert.Single(await Receive(1));
        Assert.Equal("approval.completed", completed.RoutingKey);
        Assert.NotEqual(started.Id, completed.Id);
        Assert.Equal(id, completed.Body.GetProperty("changeRequestId").GetGuid());
        Assert.Equal("Approved", completed.Body.GetProperty("status").GetString());
        Assert.Equal(["Finance"], completed.Body.GetProperty("affectedTeams").EnumerateArray().Select(t => t.GetString()));
    }
}
