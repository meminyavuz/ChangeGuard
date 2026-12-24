using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using ChangeGuard.AuditService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.AuditService.Controllers;

public record AuditEntryResponse(
    Guid Id, string Type, Guid? ActorId, string ActorName, DateTimeOffset OccurredAt, JsonElement Details);

public record AuditPageResponse(IReadOnlyList<AuditEntryResponse> Items, int Page, int PageSize, int TotalCount);

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/audit-entries")]
public class AuditEntriesController(AuditDbContext db) : ControllerBase
{
    /// <summary>Newest first. <paramref name="from"/> is included, <paramref name="to"/> is not.</summary>
    [HttpGet]
    public async Task<ActionResult<AuditPageResponse>> List(
        string? type,
        Guid? actorId,
        DateTimeOffset? from,
        DateTimeOffset? to,
        [Range(1, 1_000_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20)
    {
        // PostgreSQL only accepts times in UTC.
        var (fromUtc, toUtc) = (from?.ToUniversalTime(), to?.ToUniversalTime());
        var query = db.AuditEntries.AsNoTracking().Where(e =>
            (type == null || e.Type == type)
            && (actorId == null || e.ActorId == actorId)
            && (fromUtc == null || e.OccurredAt >= fromUtc)
            && (toUtc == null || e.OccurredAt < toUtc));

        var totalCount = await query.CountAsync();
        var entries = await query
            .OrderByDescending(e => e.OccurredAt)
            .ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();
        var items = entries
            .Select(e => new AuditEntryResponse(
                e.Id, e.Type, e.ActorId, e.ActorName, e.OccurredAt, JsonSerializer.Deserialize<JsonElement>(e.Details)))
            .ToList();

        return new AuditPageResponse(items, page, pageSize, totalCount);
    }
}
