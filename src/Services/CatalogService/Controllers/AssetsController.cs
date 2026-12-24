using System.ComponentModel.DataAnnotations;
using ChangeGuard.CatalogService.Domain;
using ChangeGuard.CatalogService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.CatalogService.Controllers;

public record SaveAssetRequest(
    [Required, StringLength(Asset.NameMaxLength)] string Name,
    [Required] AssetType? Type,
    [Required, StringLength(Asset.OwnerTeamMaxLength)] string OwnerTeam);

public record AssetResponse(Guid Id, string Name, AssetType Type, string OwnerTeam);

public record AssetPageResponse(IReadOnlyList<AssetResponse> Items, int Page, int PageSize, int TotalCount);

public record DependentSearchRequest([Required, MinLength(1), MaxLength(500)] Guid[] AssetIds);

public record DependentSearchResponse(
    IReadOnlyList<AssetResponse> Dependents, IReadOnlyList<Guid> MissingAssetIds);

[ApiController]
[Route("api/assets")]
public class AssetsController(CatalogDbContext db) : ControllerBase
{
    public const string AdminRole = "Admin";

    [HttpGet]
    public async Task<ActionResult<AssetPageResponse>> List(
        AssetType? type,
        [Range(1, 1_000_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20)
    {
        var query = db.Assets.AsNoTracking().Where(a => type == null || a.Type == type);

        var totalCount = await query.CountAsync();
        var items = await query
            .OrderBy(a => a.NormalizedName)
            .ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AssetResponse(a.Id, a.Name, a.Type, a.OwnerTeam))
            .ToListAsync();

        return new AssetPageResponse(items, page, pageSize, totalCount);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AssetResponse>> Get(Guid id)
    {
        var asset = await db.Assets.FindAsync(id);
        return asset is null ? NotFound() : ToResponse(asset);
    }

    /// <summary>Finds every asset that directly uses at least one of the given assets.</summary>
    [HttpPost("dependents/search")]
    public async Task<ActionResult<DependentSearchResponse>> SearchDependents(DependentSearchRequest request)
    {
        var assetIds = request.AssetIds.Distinct().ToArray();

        var existingIds = await db.Assets
            .Where(a => assetIds.Contains(a.Id))
            .Select(a => a.Id)
            .ToListAsync();
        var dependents = await db.Assets
            .Where(a => db.AssetDependencies.Any(d => d.AssetId == a.Id && assetIds.Contains(d.DependsOnId)))
            .OrderBy(a => a.NormalizedName)
            .ThenBy(a => a.Id)
            .Select(a => new AssetResponse(a.Id, a.Name, a.Type, a.OwnerTeam))
            .ToListAsync();

        return new DependentSearchResponse(dependents, assetIds.Except(existingIds).ToList());
    }

    [Authorize(Roles = AdminRole)]
    [HttpPost]
    public async Task<IActionResult> Create(SaveAssetRequest request)
    {
        var asset = new Asset(request.Name, request.Type!.Value, request.OwnerTeam);
        db.Assets.Add(asset);

        return await TrySaveAsync()
            ? CreatedAtAction(nameof(Get), new { id = asset.Id }, ToResponse(asset))
            : DuplicateAsset();
    }

    [Authorize(Roles = AdminRole)]
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, SaveAssetRequest request)
    {
        var asset = await db.Assets.FindAsync(id);
        if (asset is null)
        {
            return NotFound();
        }

        asset.Update(request.Name, request.Type!.Value, request.OwnerTeam);

        return await TrySaveAsync() ? NoContent() : DuplicateAsset();
    }

    [Authorize(Roles = AdminRole)]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        try
        {
            var deleted = await db.Assets.Where(a => a.Id == id).ExecuteDeleteAsync();
            return deleted == 0 ? NotFound() : NoContent();
        }
        catch (PostgresException ex) when (
            ex.SqlState is PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                detail: "Other assets depend on this asset. Remove those dependencies first.");
        }
    }

    // The unique index decides, so two simultaneous requests cannot both succeed.
    private async Task<bool> TrySaveAsync()
    {
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            return false;
        }
    }

    private ObjectResult DuplicateAsset() => Problem(
        statusCode: StatusCodes.Status409Conflict,
        detail: "An asset with the same type and name already exists.");

    private static AssetResponse ToResponse(Asset asset) =>
        new(asset.Id, asset.Name, asset.Type, asset.OwnerTeam);
}
