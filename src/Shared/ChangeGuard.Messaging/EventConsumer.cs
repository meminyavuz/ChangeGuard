using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace ChangeGuard.Messaging;

public record ReceivedEvent(Guid Id, string Type, DateTimeOffset OccurredAt, byte[] Body)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        // A missing field must not silently become null or zero.
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    public T Read<T>() =>
        JsonSerializer.Deserialize<T>(Body, JsonOptions) ?? throw new JsonException("The event is empty.");
}

public interface IEventHandler
{
    /// <summary>
    /// The same event may arrive more than once. A <see cref="JsonException"/> sets the event aside,
    /// any other exception makes it arrive again.
    /// </summary>
    Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken);
}

public static class EventConsumerExtensions
{
    /// <summary>Handles the events of the given types one by one, in the order in which they arrive.</summary>
    public static void AddEventConsumer<THandler>(
        this WebApplicationBuilder builder, string queue, params string[] eventTypes)
        where THandler : class, IEventHandler
    {
        var factory = RabbitMqSettings.CreateConnectionFactory(
            builder.Configuration, builder.Environment.ApplicationName);
        builder.Services.AddScoped<THandler>();
        builder.Services.AddHostedService(services => new EventConsumer<THandler>(
            factory, queue, eventTypes,
            services.GetRequiredService<IServiceScopeFactory>(),
            services.GetRequiredService<ILogger<EventConsumer<THandler>>>()));
    }
}

internal class EventConsumer<THandler>(
    ConnectionFactory factory,
    string queue,
    string[] eventTypes,
    IServiceScopeFactory scopes,
    ILogger<EventConsumer<THandler>> logger) : BackgroundService
    where THandler : class, IEventHandler
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeUntilDisconnectedAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "The connection for queue {Queue} failed and is tried again.", queue);
            }

            await Task.Delay(RetryDelay, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task ConsumeUntilDisconnectedAsync(CancellationToken cancellationToken)
    {
        await using var connection = await factory.CreateConnectionAsync(cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        await DeclareQueuesAsync(channel, cancellationToken);
        await channel.BasicQosAsync(0, prefetchCount: 1, global: false, cancellationToken);

        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        channel.ChannelShutdownAsync += (_, _) =>
        {
            disconnected.TrySetResult();
            return Task.CompletedTask;
        };
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.UnregisteredAsync += (_, _) =>
        {
            disconnected.TrySetResult();
            return Task.CompletedTask;
        };
        consumer.ReceivedAsync += (_, delivery) => HandleAsync(channel, delivery, cancellationToken);
        await channel.BasicConsumeAsync(queue, autoAck: false, consumer, cancellationToken);

        await disconnected.Task.WaitAsync(cancellationToken);
    }

    private async Task DeclareQueuesAsync(IChannel channel, CancellationToken cancellationToken)
    {
        var deadLetterQueue = $"{queue}.dead";
        await channel.ExchangeDeclareAsync(
            RabbitMqSettings.Exchange, ExchangeType.Topic, durable: true, cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(
            deadLetterQueue, durable: true, exclusive: false, autoDelete: false, cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(
            queue, durable: true, exclusive: false, autoDelete: false,
            new Dictionary<string, object?>
            {
                // A rejected event moves to the dead letter queue, where a person can look at it.
                ["x-dead-letter-exchange"] = "",
                ["x-dead-letter-routing-key"] = deadLetterQueue
            },
            cancellationToken: cancellationToken);
        foreach (var eventType in eventTypes)
        {
            await channel.QueueBindAsync(
                queue, RabbitMqSettings.Exchange, eventType, cancellationToken: cancellationToken);
        }
    }

    private async Task HandleAsync(
        IChannel channel, BasicDeliverEventArgs delivery, CancellationToken cancellationToken)
    {
        // The body is only valid until the first await.
        var body = delivery.Body.ToArray();
        var messageId = delivery.BasicProperties.MessageId;
        try
        {
            if (!Guid.TryParse(messageId, out var id))
            {
                throw new JsonException("The event has no valid message id.");
            }

            var occurredAt = DateTimeOffset.FromUnixTimeSeconds(delivery.BasicProperties.Timestamp.UnixTime);
            await using (var scope = scopes.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<THandler>().HandleAsync(
                    new ReceivedEvent(id, delivery.RoutingKey, occurredAt, body), cancellationToken);
            }

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Not acknowledged, so it arrives again after the restart.
        }
        catch (JsonException ex)
        {
            Activity.Current?.SetStatus(ActivityStatusCode.Error, "The event cannot be read.");
            logger.LogError(
                ex, "Event {MessageId} ({Type}) cannot be read and is moved to {Queue}.dead.",
                messageId, delivery.RoutingKey, queue);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, cancellationToken);
        }
        catch (Exception ex) when (channel.IsOpen)
        {
            Activity.Current?.SetStatus(ActivityStatusCode.Error, "The event could not be handled.");
            logger.LogWarning(
                ex, "Event {MessageId} ({Type}) could not be handled and is tried again.",
                messageId, delivery.RoutingKey);
            await Task.Delay(RetryDelay, cancellationToken);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, cancellationToken);
        }
    }
}
