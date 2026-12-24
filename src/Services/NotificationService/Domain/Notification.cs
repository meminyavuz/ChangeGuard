namespace ChangeGuard.NotificationService.Domain;

public enum NotificationType
{
    ApprovalStarted,
    ChangeApproved,
    ChangeRejected
}

public class Notification
{
    public Guid Id { get; private set; }
    public Guid EventId { get; private set; }
    public Guid UserId { get; private set; }
    public NotificationType Type { get; private set; }
    public Guid ChangeRequestId { get; private set; }
    public string Title { get; private set; } = string.Empty;

    /// <summary>The affected teams that the user follows. Empty when the user is only the requester.</summary>
    public List<string> Teams { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ReadAt { get; private set; }

    private Notification()
    {
    }

    public Notification(
        Guid eventId, Guid userId, NotificationType type, Guid changeRequestId, string title,
        List<string> teams, DateTimeOffset createdAt)
    {
        Id = Guid.CreateVersion7();
        EventId = eventId;
        UserId = userId;
        Type = type;
        ChangeRequestId = changeRequestId;
        Title = title;
        Teams = teams;
        CreatedAt = createdAt;
    }
}
