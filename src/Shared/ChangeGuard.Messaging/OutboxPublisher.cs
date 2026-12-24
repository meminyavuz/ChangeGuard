using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace ChangeGuard.Messaging;

public static class OutboxPublisherExtensions
{
    /// <summary>Sends the events in the outbox of <typeparamref name="TDbContext"/> in the background.</summary>
    public static void AddOutboxPublisher<TDbContext>(this WebApplicationBuilder builder)
        where TDbContext : DbContext
    {
        var factory = RabbitMqSettings.CreateConnectionFactory(
            builder.Configuration, builder.Environment.ApplicationName);
        builder.Services.AddHostedService(services => new OutboxPublisher<TDbContext>(
            factory,
            services.GetRequiredService<IServiceScopeFactory>(),
            services.GetRequiredService<ILogger<OutboxPublisher<TDbContext>>>()));
    }
}

/// <summary>
/// An event may be sent twice when the service stops between sending and deleting it,
/// so consumers must ignore a message id they have already handled.
/// </summary>
internal class OutboxPublisher<TDbContext>(
    ConnectionFactory factory, IServiceScopeFactory scopes, ILogger<OutboxPublisher<TDbContext>> logger)
    : BackgroundService
    where TDbContext : DbContext
{
    private static readonly ActivitySource Tracing = new("ChangeGuard.Messaging");
    private const int BatchSize = 50;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PublishUntilDisconnectedAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Events could not be sent. They stay in the outbox and are tried again.");
                await Task.Delay(RetryDelay, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task PublishUntilDisconnectedAsync(CancellationToken cancellationToken)
    {
        await using var connection = await factory.CreateConnectionAsync(cancellationToken);
        // With confirmations, publishing only completes once the broker has accepted the message.
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);
        await channel.ExchangeDeclareAsync(
            RabbitMqSettings.Exchange, ExchangeType.Topic, durable: true, cancellationToken: cancellationToken);

        while (channel.IsOpen)
        {
            if (await PublishBatchAsync(channel, cancellationToken) < BatchSize)
            {
                await Task.Delay(PollInterval, cancellationToken);
            }
        }
    }

    private async Task<int> PublishBatchAsync(IChannel channel, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Rows locked by another instance of this service are skipped.
        var messages = await db.Set<OutboxMessage>()
            .FromSql($"""SELECT * FROM "OutboxMessages" ORDER BY "OccurredAt", "Id" LIMIT {BatchSize} FOR UPDATE SKIP LOCKED""")
            .ToListAsync(cancellationToken);
        foreach (var message in messages)
        {
            // Continues the trace of the request, which ended before the event is sent.
            using var step = Tracing.StartActivity(
                $"outbox {message.Type}", ActivityKind.Internal, parentId: message.TraceParent);
            var properties = new BasicProperties
            {
                MessageId = message.Id.ToString(),
                Type = message.Type,
                ContentType = "application/json",
                Timestamp = new AmqpTimestamp(message.OccurredAt.ToUnixTimeSeconds()),
                Persistent = true
            };
            await channel.BasicPublishAsync(
                RabbitMqSettings.Exchange, message.Type, mandatory: false, properties,
                Encoding.UTF8.GetBytes(message.Payload), cancellationToken);
            db.Remove(message);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return messages.Count;
    }
}
