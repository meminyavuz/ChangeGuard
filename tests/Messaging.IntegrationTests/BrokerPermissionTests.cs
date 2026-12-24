using ChangeGuard.Testing;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace ChangeGuard.Messaging.IntegrationTests;

public sealed class BrokerFixture : IAsyncLifetime
{
    public TestBroker Broker { get; } = new();

    public Task InitializeAsync() => Broker.StartAsync();

    public Task DisposeAsync() => Broker.DisposeAsync().AsTask();
}

/// <summary>What a service could do with its own user, for example after somebody took it over.</summary>
public class BrokerPermissionTests(BrokerFixture fixture) : IClassFixture<BrokerFixture>
{
    private const string Exchange = "changeguard.events";
    private const int AccessRefused = 403;

    private static readonly Dictionary<string, string[]> SentEvents = new()
    {
        ["identity_service"] =
            ["role.granted", "role.revoked", "password.reset", "client.created", "client.secret-renewed", "client.deleted"],
        ["catalog_service"] =
            ["asset.created", "asset.updated", "asset.deleted", "asset.client-changed", "dependency.added", "dependency.removed"],
        ["change_request_service"] = ["change-request.submitted", "change-request.cancelled"],
        ["approval_service"] = ["approval.started", "approval.decided", "approval.completed"],
        ["notification_service"] = [],
        ["audit_service"] = []
    };

    public static TheoryData<string> Services => [.. SentEvents.Keys];

    private async Task<TResult> As<TResult>(string user, Func<IChannel, Task<TResult>> action)
    {
        await using var connection = await fixture.Broker.ConnectAsync(user);
        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true));
        return await action(channel);
    }

    private Task Publish(string user, string exchange, string routingKey) =>
        As(user, async channel =>
        {
            // Mandatory: fails when no queue receives the event.
            await channel.BasicPublishAsync(exchange, routingKey, mandatory: true, new BasicProperties(), "{}"u8.ToArray());
            return true;
        });

    private async Task AssertRefused(string user, string what, Func<IChannel, Task> action)
    {
        var reason = await As(user, async channel =>
        {
            var exception = await Record.ExceptionAsync(() => action(channel));
            Assert.True(exception is not null, $"{user} may {what}.");
            return channel.CloseReason ?? (exception as OperationInterruptedException)?.ShutdownReason;
        });
        Assert.True(reason?.ReplyCode == AccessRefused, $"{user}, {what}: {reason}");
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task Service_sends_its_own_events(string user)
    {
        foreach (var type in SentEvents[user])
        {
            await Publish(user, Exchange, type);
        }
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task Service_cannot_send_the_events_of_another_service(string user)
    {
        var others = SentEvents.Where(s => s.Key != user).SelectMany(s => s.Value);
        foreach (var type in others.Append("unknown.event").Append("x" + SentEvents[user].FirstOrDefault()))
        {
            await AssertRefused(user, $"send {type}", channel => channel.BasicPublishAsync(
                Exchange, type, mandatory: false, new BasicProperties(), "{}"u8.ToArray()).AsTask());
        }
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task Service_cannot_write_to_a_queue_directly(string user)
    {
        // The default exchange delivers to the queue with the given name and ignores the type of the event.
        foreach (var queue in new[] { "audit-service", "notification-service" })
        {
            await AssertRefused(user, $"write to {queue}", channel => channel.BasicPublishAsync(
                "", queue, mandatory: false, new BasicProperties(), "{}"u8.ToArray()).AsTask());
        }
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task Service_reads_only_its_own_queue(string user)
    {
        foreach (var queue in new[] { "audit-service", "audit-service.dead", "notification-service", "notification-service.dead" })
        {
            if (queue == user.Replace('_', '-'))
            {
                await As(user, channel => channel.BasicConsumeAsync(queue, autoAck: false, new AsyncEventingBasicConsumer(channel)));
                continue;
            }

            await AssertRefused(user, $"read {queue}", channel =>
                channel.BasicConsumeAsync(queue, autoAck: false, new AsyncEventingBasicConsumer(channel)));
        }
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task Service_cannot_change_queues_and_exchanges(string user)
    {
        await AssertRefused(user, "create a queue", c => c.QueueDeclareAsync("new-queue", true, false, false));
        await AssertRefused(user, "create an exchange", c => c.ExchangeDeclareAsync("new-exchange", ExchangeType.Fanout));
        // Otherwise a consumer could subscribe to events that are not meant for it.
        var ownQueue = SentEvents[user].Length == 0 ? user.Replace('_', '-') : "audit-service";
        await AssertRefused(user, "bind a queue", c => c.QueueBindAsync(ownQueue, Exchange, "password.*"));
        await AssertRefused(user, "delete a queue", c => c.QueueDeleteAsync("audit-service.dead"));
        await AssertRefused(user, "delete the exchange", c => c.ExchangeDeleteAsync(Exchange, ifUnused: true));
    }
}
