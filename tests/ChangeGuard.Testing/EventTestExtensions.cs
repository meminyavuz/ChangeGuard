using System.Text.Json;
using ChangeGuard.Messaging;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ChangeGuard.Testing;

public record OutboxEvent(string Type, JsonElement Body)
{
    public string? Text(string property) => Body.GetProperty(property).GetString();
    public string? ActorName => Body.GetProperty("actor").GetProperty("name").GetString();
}

public static class EventTestExtensions
{
    // Nothing listens on this port.
    public const int NoBroker = 1;

    /// <summary>Without a broker the service must keep working, and its events stay in the outbox.</summary>
    public static IWebHostBuilder UseBroker(
        this IWebHostBuilder builder, string user = "nobody", int port = NoBroker) =>
        builder
            .UseSetting("RabbitMq:Host", "127.0.0.1")
            .UseSetting("RabbitMq:Port", port.ToString())
            .UseSetting("RabbitMq:UserName", user)
            .UseSetting("RabbitMq:Password", user);

    /// <summary>Reads the unsent events that mention the given id, oldest first.</summary>
    public static async Task<OutboxEvent[]> OutboxEventsAsync<TDbContext>(this IServiceProvider services, Guid id)
        where TDbContext : DbContext
    {
        using var scope = services.CreateScope();
        var messages = await scope.ServiceProvider.GetRequiredService<TDbContext>().Set<OutboxMessage>()
            .Where(m => m.Payload.Contains(id.ToString()))
            .OrderBy(m => m.OccurredAt)
            .ToListAsync();
        return [.. messages.Select(m => new OutboxEvent(m.Type, JsonSerializer.Deserialize<JsonElement>(m.Payload)))];
    }
}
