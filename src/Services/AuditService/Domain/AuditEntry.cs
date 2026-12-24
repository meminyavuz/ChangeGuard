namespace ChangeGuard.AuditService.Domain;

/// <summary>Something that happened in one of the services. It is never changed or deleted.</summary>
public class AuditEntry
{
    /// <summary>The id of the event, so an event that arrives twice cannot be stored twice.</summary>
    public Guid Id { get; private set; }
    public string Type { get; private set; } = string.Empty;

    /// <summary>Null when the system itself acted.</summary>
    public Guid? ActorId { get; private set; }
    public string ActorName { get; private set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>The rest of the event as JSON.</summary>
    public string Details { get; private set; } = string.Empty;

    private AuditEntry()
    {
    }

    public AuditEntry(Guid id, string type, Guid? actorId, string actorName, DateTimeOffset occurredAt, string details)
    {
        Id = id;
        Type = type;
        ActorId = actorId;
        ActorName = actorName;
        OccurredAt = occurredAt;
        Details = details;
    }
}
