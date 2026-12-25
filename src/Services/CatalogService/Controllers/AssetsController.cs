using System.ComponentModel.DataAnnotations;
using ChangeGuard.CatalogService.Domain;
using ChangeGuard.CatalogService.Infrastructure.Persistence;
using ChangeGuard.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.CatalogService.Controllers;

public record SaveAssetRequest(
    [Required, StringLength(Asset.NameMaxLength)] string Name,
    [Required] AssetType? Type,
    [Required, StringLength(Asset.OwnerTeamMaxLength)] string OwnerTeam);

public record AssetResponse(Guid Id, string Name, AssetType Type, string OwnerTeam, Guid? ManagedByClientId);

/// <param name="DependentCount">How many assets use it directly.</param>
public record AssetListItem(
    Guid Id, string Name, AssetType Type, string OwnerTeam, Guid? ManagedByClientId, int DependentCount);

/// <param name="UsedBy">Everything that is known to use this column.</param>
public record ColumnResponse(string Name, string DataType, IReadOnlyList<AssetName> UsedBy);

public record AssetName(Guid Id, string Name);

/// <param name="UnknownUsers">They use the asset, but nobody knows which columns.</param>
public record AssetColumnsResponse(IReadOnlyList<ColumnResponse> Columns, IReadOnlyList<AssetName> UnknownUsers);

public record TeamResponse(string Name, int AssetCount);

public record AssetPageResponse(IReadOnlyList<AssetListItem> Items, int Page, int PageSize, int TotalCount);

public record DependentSearchRequest([Required, MinLength(1), MaxLength(500)] Guid[] AssetIds);

/// <summary>One asset uses another one directly.</summary>
public record AssetUsage(Guid AssetId, Guid DependsOnId);

/// <param name="Usages">Which dependent uses which of the given assets.</param>
public record DependentSearchResponse(
    IReadOnlyList<AssetResponse> Dependents, IReadOnlyList<AssetUsage> Usages, IReadOnlyList<Guid> MissingAssetIds);

[ApiController]
[Route("api/assets")]
public class AssetsController(CatalogDbContext db) : ControllerBase
{
    public const string AdminRole = "Admin";

    [HttpGet]
    public async Task<ActionResult<AssetPageResponse>> List(
        AssetType? type,
        [StringLength(Asset.NameMaxLength)] string? search,
        [StringLength(Asset.OwnerTeamMaxLength)] string? ownerTeam,
        [Range(1, 1_000_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20)
    {
        var query = db.Assets.AsNoTracking().Where(a => type == null || a.Type == type);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var part = Asset.Normalize(search);
            query = query.Where(a => a.NormalizedName.Contains(part));
        }

        if (!string.IsNullOrWhiteSpace(ownerTeam))
        {
            // PostgreSQL compares both sides, because .NET changes the case of letters such as "İ" differently.
            // The name is text, so characters with a meaning in SQL patterns lose it.
            var team = ownerTeam.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
            query = query.Where(a => EF.Functions.ILike(a.OwnerTeam, team, @"\"));
        }

        var totalCount = await query.CountAsync();
        var items = await query
            .OrderBy(a => a.NormalizedName)
            .ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AssetListItem(
                a.Id, a.Name, a.Type, a.OwnerTeam, a.ManagedByClientId,
                db.AssetDependencies.Count(d => d.DependsOnId == a.Id)))
            .ToListAsync();

        return new AssetPageResponse(items, page, pageSize, totalCount);
    }

    /// <summary>The teams are plain text in the assets, and different casing means the same team.</summary>
    [HttpGet("teams")]
    public async Task<ActionResult<List<TeamResponse>>> Teams() =>
        await db.Assets
            .GroupBy(a => a.OwnerTeam.ToLower())
            .OrderBy(g => g.Key)
            .Select(g => new TeamResponse(g.Min(a => a.OwnerTeam)!, g.Count()))
            .ToListAsync();

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AssetResponse>> Get(Guid id)
    {
        var asset = await db.Assets.FindAsync(id);
        return asset is null ? NotFound() : ToResponse(asset);
    }

    /// <summary>The columns of a table or view, and who uses each of them. Empty when it was not imported.</summary>
    [HttpGet("{id:guid}/columns")]
    public async Task<ActionResult<AssetColumnsResponse>> Columns(Guid id)
    {
        if (!await db.Assets.AnyAsync(a => a.Id == id))
        {
            return NotFound();
        }

        var columns = await db.AssetColumns.AsNoTracking()
            .Where(c => c.AssetId == id)
            .OrderBy(c => c.Position).ThenBy(c => c.Name)
            .ToListAsync();
        var users = await (
            from dependency in db.AssetDependencies
            join asset in db.Assets on dependency.AssetId equals asset.Id
            where dependency.DependsOnId == id
            orderby asset.NormalizedName, asset.Id
            select new { Asset = new AssetName(asset.Id, asset.Name), dependency.Columns }).ToListAsync();

        return new AssetColumnsResponse(
            [.. columns.Select(c => new ColumnResponse(
                c.Name, c.DataType, [.. users.Where(u => u.Columns?.Contains(c.Name) == true).Select(u => u.Asset)]))],
            [.. users.Where(u => u.Columns is null).Select(u => u.Asset)]);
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
            .Select(a => new AssetResponse(a.Id, a.Name, a.Type, a.OwnerTeam, a.ManagedByClientId))
            .ToListAsync();
        var usages = await db.AssetDependencies
            .Where(d => assetIds.Contains(d.DependsOnId))
            .Select(d => new AssetUsage(d.AssetId, d.DependsOnId))
            .ToListAsync();

        return new DependentSearchResponse(dependents, usages, assetIds.Except(existingIds).ToList());
    }

    [Authorize(Roles = AdminRole)]
    [HttpPost]
    public async Task<IActionResult> Create(SaveAssetRequest request)
    {
        var asset = new Asset(request.Name, request.Type!.Value, request.OwnerTeam);
        db.Assets.Add(asset);
        db.AddEvent("asset.created", User.ToEventActor(), ToEvent(asset));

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

        var previous = new AssetValues(asset.Name, asset.Type, asset.OwnerTeam);
        asset.Update(request.Name, request.Type!.Value, request.OwnerTeam);
        if (new AssetValues(asset.Name, asset.Type, asset.OwnerTeam) == previous)
        {
            return NoContent();
        }

        db.AddEvent("asset.updated", User.ToEventActor(), new AssetUpdated(
            asset.Id, asset.Name, asset.Type, asset.OwnerTeam, previous));

        return await TrySaveAsync() ? NoContent() : DuplicateAsset();
    }

    [Authorize(Roles = AdminRole)]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var asset = await db.Assets.FindAsync(id);
        if (asset is null)
        {
            return NotFound();
        }

        db.Assets.Remove(asset);
        db.AddEvent("asset.deleted", User.ToEventActor(), ToEvent(asset));
        try
        {
            await db.SaveChangesAsync();
            return NoContent();
        }
        catch (DbUpdateConcurrencyException)
        {
            // A simultaneous request deleted it first.
            return NotFound();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation
        })
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                detail: "Other assets depend on this asset. Remove those dependencies first.");
        }
    }

    /// <summary>From now on the program keeps the asset up to date, and no other program can change it.</summary>
    [Authorize(Roles = AdminRole)]
    [HttpPut("{id:guid}/client/{clientId:guid}")]
    public Task<IActionResult> HandOver(Guid id, Guid clientId) => ChangeClient(id, clientId);

    [Authorize(Roles = AdminRole)]
    [HttpDelete("{id:guid}/client")]
    public Task<IActionResult> TakeBack(Guid id) => ChangeClient(id, null);

    private async Task<IActionResult> ChangeClient(Guid id, Guid? clientId)
    {
        var asset = await db.Assets.FindAsync(id);
        if (asset is null)
        {
            return NotFound();
        }

        if (asset.ManagedByClientId != clientId)
        {
            db.AddEvent("asset.client-changed", User.ToEventActor(), new AssetClientChanged(
                asset.Id, asset.Name, clientId, asset.ManagedByClientId));
            asset.HandOverTo(clientId);
            await db.SaveChangesAsync();
        }

        return NoContent();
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

    private static AssetEvent ToEvent(Asset asset) =>
        new(asset.Id, asset.Name, asset.Type, asset.OwnerTeam);

    private static AssetResponse ToResponse(Asset asset) =>
        new(asset.Id, asset.Name, asset.Type, asset.OwnerTeam, asset.ManagedByClientId);
}
