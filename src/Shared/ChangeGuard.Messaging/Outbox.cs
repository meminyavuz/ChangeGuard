using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.Messaging;

/// <summary>An event waiting to be sent. The row is deleted once the broker has accepted the event.</summary>
public class OutboxMessage
{
    public Guid Id { get; private set; }
    public string Type { get; private set; } = string.Empty;
    public string Payload { get; private set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; private set; }

    private OutboxMessage()
    {
    }

    public OutboxMessage(string type, string payload)
    {
        Id = Guid.CreateVersion7();
        Type = type;
        Payload = payload;
        OccurredAt = DateTimeOffset.UtcNow;
    }
}

public static class OutboxExtensions
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static void AddOutbox(this ModelBuilder builder) =>
        builder.Entity<OutboxMessage>(message =>
        {
            message.ToTable("OutboxMessages");
            message.Property(m => m.Id).ValueGeneratedNever();
            message.Property(m => m.Type).HasMaxLength(100);
            message.HasIndex(m => m.OccurredAt);
        });

    /// <summary>
    /// Adds an event that is saved together with the other changes, so that
    /// neither the change nor its event can exist without the other.
    /// </summary>
    public static void AddEvent<T>(this DbContext db, string type, EventActor actor, T body)
    {
        var payload = JsonSerializer.SerializeToNode(body, JsonOptions)!.AsObject();
        payload["actor"] = JsonSerializer.SerializeToNode(actor, JsonOptions);
        db.Add(new OutboxMessage(type, payload.ToJsonString(JsonOptions)));
    }
}
