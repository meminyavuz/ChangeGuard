using ChangeGuard.CatalogService.Infrastructure.Persistence;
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

        try
        {
            // A repeated or simultaneous identical request changes nothing.
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO "AssetDependencies" ("AssetId", "DependsOnId")
                VALUES ({id}, {dependsOnId})
                ON CONFLICT DO NOTHING
                """);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return NotFound();
        }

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

        await db.AssetDependencies
            .Where(d => d.AssetId == id && d.DependsOnId == dependsOnId)
            .ExecuteDeleteAsync();

        return NoContent();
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
            .Select(a => new AssetResponse(a.Id, a.Name, a.Type, a.OwnerTeam))
            .ToListAsync();
    }
}
