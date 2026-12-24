using System.Text.Json;
using ChangeGuard.Messaging;
using ChangeGuard.NotificationService.Domain;
using ChangeGuard.NotificationService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.NotificationService.Application;

/// <summary>Turns the events of the Approval Service into notifications.</summary>
public class ApprovalEventHandler(NotificationDbContext db) : IEventHandler
{
    public const string Started = "approval.started";
    public const string Completed = "approval.completed";

    private enum ApprovalResult
    {
        Approved,
        Rejected
    }

    private record ApprovalStarted(Guid ChangeRequestId, string Title, IReadOnlyList<string> AffectedTeams);

    private record ApprovalCompleted(
        Guid ChangeRequestId, string Title, Guid RequesterId, ApprovalResult Status, IReadOnlyList<string> AffectedTeams);

    public Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        switch (received.Type)
        {
            case Started:
                var started = received.Read<ApprovalStarted>();
                return NotifyAsync(
                    received, NotificationType.ApprovalStarted, started.ChangeRequestId, started.Title,
                    started.AffectedTeams, requesterId: null, cancellationToken);
            case Completed:
                var completed = received.Read<ApprovalCompleted>();
                var type = completed.Status == ApprovalResult.Approved
                    ? NotificationType.ChangeApproved
                    : NotificationType.ChangeRejected;
                return NotifyAsync(
                    received, type, completed.ChangeRequestId, completed.Title,
                    completed.AffectedTeams, completed.RequesterId, cancellationToken);
            default:
                throw new JsonException($"Unknown event type '{received.Type}'.");
        }
    }

    private async Task NotifyAsync(
        ReceivedEvent received, NotificationType type, Guid changeRequestId, string title,
        IReadOnlyList<string> affectedTeams, Guid? requesterId, CancellationToken cancellationToken)
    {
        if (await db.Notifications.AnyAsync(n => n.EventId == received.Id, cancellationToken))
        {
            return;
        }

        var normalizedTeams = affectedTeams.Select(TeamSubscription.Normalize).ToArray();
        var subscriptions = await db.TeamSubscriptions
            .Where(s => normalizedTeams.Contains(s.NormalizedTeam))
            .Select(s => new { s.UserId, s.NormalizedTeam })
            .ToListAsync(cancellationToken);

        var teamsByUser = subscriptions
            .GroupBy(s => s.UserId, s => s.NormalizedTeam)
            .ToDictionary(
                user => user.Key,
                user => affectedTeams.Where(t => user.Contains(TeamSubscription.Normalize(t))).ToList());
        if (requesterId is { } id)
        {
            teamsByUser.TryAdd(id, []);
        }

        db.Notifications.AddRange(teamsByUser.Select(user => new Notification(
            received.Id, user.Key, type, changeRequestId, title, user.Value, received.OccurredAt)));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            // Another instance of this service handled the same event at the same time.
        }
    }
}
