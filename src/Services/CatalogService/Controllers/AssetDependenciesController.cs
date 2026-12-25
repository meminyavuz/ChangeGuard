using ChangeGuard.CatalogService.Domain;
using ChangeGuard.CatalogService.Infrastructure.Persistence;
using ChangeGuard.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.CatalogService.Controllers;

[ApiController]
[Route("api/assets/{id:guid}")]
public class AssetDependenciesController(CatalogDbContext db) : ControllerBase
{
    [HttpGet("dependencies")]
    public Task<ActionResult<List<AssetResponse>>> Dependencies(Guid id) =>
        ListRelated(id, db.AssetDependencies.Where(d => d.AssetId == id).Select(d => d.DependsOnId));

    [HttpGet("dependents")]
    public Task<ActionResult<List<AssetResponse>>> Dependents(Guid id) =>
        ListRelated(id, db.AssetDependencies.Where(d => d.DependsOnId == id).Select(d => d.AssetId));

    [Authorize(Roles = AssetsController.AdminRole)]
    [HttpPut("dependencies/{dependsOnId:guid}")]
    public async Task<IActionResult> Add(Guid id, Guid dependsOnId)
    {
        if (id == dependsOnId)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "An asset cannot depend on itself.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        int added;
        try
        {
            // A repeated or simultaneous identical request changes nothing.
            added = await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO "AssetDependencies" ("AssetId", "DependsOnId", "DeclaredByClient", "ImportedFromDatabase")
                VALUES ({id}, {dependsOnId}, FALSE, FALSE)
                ON CONFLICT DO NOTHING
                """);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return NotFound();
        }

        if (added > 0)
        {
            await AddEventAsync("dependency.added", id, dependsOnId);
        }
        else
        {
            // The admin vouches for it from now on, so the next sync or import must not remove it.
            // It can mean more than the imported columns, so they do not count anymore.
            await db.AssetDependencies
                .Where(d => d.AssetId == id && d.DependsOnId == dependsOnId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(d => d.DeclaredByClient, false)
                    .SetProperty(d => d.ImportedFromDatabase, false)
                    .SetProperty(d => d.Columns, (string[]?)null));
        }

        await transaction.CommitAsync();
        return NoContent();
    }

    [Authorize(Roles = AssetsController.AdminRole)]
    [HttpDelete("dependencies/{dependsOnId:guid}")]
    public async Task<IActionResult> Remove(Guid id, Guid dependsOnId)
    {
        if (!await AssetExists(id) || !await AssetExists(dependsOnId))
        {
            return NotFound();
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var removed = await db.AssetDependencies
            .Where(d => d.AssetId == id && d.DependsOnId == dependsOnId)
            .ExecuteDeleteAsync();
        if (removed > 0)
        {
            await AddEventAsync("dependency.removed", id, dependsOnId);
        }

        await transaction.CommitAsync();

        return NoContent();
    }

    private async Task AddEventAsync(string type, Guid id, Guid dependsOnId)
    {
        var names = await db.Assets
            .Where(a => a.Id == id || a.Id == dependsOnId)
            .ToDictionaryAsync(a => a.Id, a => a.Name);
        db.AddEvent(type, User.ToEventActor(), new DependencyEvent(
            id, names.GetValueOrDefault(id, ""), dependsOnId, names.GetValueOrDefault(dependsOnId, "")));
        await db.SaveChangesAsync();
    }

    private Task<bool> AssetExists(Guid id) => db.Assets.AnyAsync(a => a.Id == id);

    private async Task<ActionResult<List<AssetResponse>>> ListRelated(Guid id, IQueryable<Guid> relatedIds)
    {
        if (!await AssetExists(id))
        {
            return NotFound();
        }

        return await db.Assets
            .Where(a => relatedIds.Contains(a.Id))
            .OrderBy(a => a.NormalizedName)
            .ThenBy(a => a.Id)
            .Select(a => new AssetResponse(a.Id, a.Name, a.Type, a.OwnerTeam, a.ManagedByClientId))
            .ToListAsync();
    }
}
