using System.Text.Json.Nodes;
using ChangeGuard.AuditService.Domain;
using ChangeGuard.AuditService.Infrastructure.Persistence;
using ChangeGuard.Messaging;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.AuditService.Application;

/// <summary>Stores every event, also of types that did not exist when this service was written.</summary>
public class AuditEventHandler(AuditDbContext db) : IEventHandler
{
    private record AuditedEvent(EventActor Actor);

    public async Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        var actor = received.Read<AuditedEvent>().Actor;
        if (await db.AuditEntries.AnyAsync(e => e.Id == received.Id, cancellationToken))
        {
            return;
        }

        var details = received.Read<JsonObject>();
        details.Remove("actor");
        db.AuditEntries.Add(new AuditEntry(
            received.Id, received.Type, actor.Id, actor.Name, received.OccurredAt, details.ToJsonString()));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            // Another instance of this service stored the same event at the same time.
        }
    }
}
