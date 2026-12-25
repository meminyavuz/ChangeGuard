using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ChangeGuard.NotificationService.Domain;
using ChangeGuard.NotificationService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.NotificationService.Controllers;

public record NotificationResponse(
    Guid Id,
    NotificationType Type,
    Guid ChangeRequestId,
    string Title,
    IReadOnlyList<string> Teams,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt);

public record MarkAsReadRequest([Required, MinLength(1), MaxLength(100)] Guid[] Ids);

public record NotificationPageResponse(
    IReadOnlyList<NotificationResponse> Items, int Page, int PageSize, int TotalCount, int UnreadCount);

[ApiController]
[Route("api/notifications")]
public class NotificationsController(NotificationDbContext db) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue("sub")!);

    [HttpGet]
    public async Task<ActionResult<NotificationPageResponse>> List(
        bool unreadOnly = false,
        [Range(1, 1_000_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20)
    {
        var mine = db.Notifications.AsNoTracking().Where(n => n.UserId == UserId);
        var query = mine.Where(n => !unreadOnly || n.ReadAt == null);

        // One query, so that a notification arriving in between cannot make the counts disagree.
        var counts = await mine
            .GroupBy(_ => 1)
            .Select(all => new { Total = all.Count(), Unread = all.Count(n => n.ReadAt == null) })
            .SingleOrDefaultAsync();
        var unreadCount = counts?.Unread ?? 0;
        var totalCount = unreadOnly ? unreadCount : counts?.Total ?? 0;
        var items = await query
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(n => new NotificationResponse(
                n.Id, n.Type, n.ChangeRequestId, n.Title, n.Teams, n.CreatedAt, n.ReadAt))
            .ToListAsync();

        return new NotificationPageResponse(items, page, pageSize, totalCount, unreadCount);
    }

    /// <summary>
    /// Marks the notifications that the user has on the screen. It asks for their ids, so that one
    /// that arrives in the meantime stays unread. Ids of other users are ignored.
    /// </summary>
    [HttpPut("read")]
    public async Task<IActionResult> MarkSeveralAsRead(MarkAsReadRequest request)
    {
        await db.Notifications
            .Where(n => n.UserId == UserId && n.ReadAt == null && request.Ids.Contains(n.Id))
            .ExecuteUpdateAsync(n => n.SetProperty(x => x.ReadAt, DateTimeOffset.UtcNow));
        return NoContent();
    }

    /// <summary>Marking a notification again keeps the time at which it was first read.</summary>
    [HttpPut("{id:guid}/read")]
    public async Task<IActionResult> MarkAsRead(Guid id)
    {
        var updated = await db.Notifications
            .Where(n => n.Id == id && n.UserId == UserId)
            .ExecuteUpdateAsync(n => n.SetProperty(x => x.ReadAt, x => x.ReadAt ?? DateTimeOffset.UtcNow));
        return updated == 0 ? NotFound() : NoContent();
    }
}
