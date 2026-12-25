using System.ComponentModel.DataAnnotations;
using ChangeGuard.Authentication;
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
public record ColumnResponse(string Name, string DataType, IReadOnlyList<ColumnUser> UsedBy);

/// <param name="LastSeenAt">When its queries were last seen to use it. Null when the structure of the database says so.</param>
public record ColumnUser(Guid Id, string Name, DateTimeOffset? LastSeenAt);

public record AssetName(Guid Id, string Name);

/// <param name="UnknownUsers">They use the asset, but nobody knows all the columns.</param>
/// <param name="QueriesUntil">When the queries of the database were last read, or null when they never were.</param>
public record AssetColumnsResponse(
    IReadOnlyList<ColumnResponse> Columns,
    IReadOnlyList<AssetName> UnknownUsers,
    DateTimeOffset? QueriesSince,
    DateTimeOffset? QueriesUntil);

public record TeamResponse(string Name, int AssetCount);

public record AssetPageResponse(IReadOnlyList<AssetListItem> Items, int Page, int PageSize, int TotalCount);

/// <summary>Only these columns of the asset matter.</summary>
public record ColumnFilter(
    [Required] Guid? AssetId,
    [Required, MinLength(1), MaxLength(1600)] string[] Names);

/// <param name="Columns">For assets of which only some columns matter. Of the others every user is returned.</param>
public record DependentSearchRequest(
    [Required, MinLength(1), MaxLength(500)] Guid[] AssetIds,
    [MaxLength(500)] ColumnFilter[]? Columns);

/// <param name="LastSeenAt">When its queries were last seen to use it. Null when the structure of the database says so.</param>
public record UsedColumn(string Name, DateTimeOffset? LastSeenAt);

/// <summary>One asset uses another one directly.</summary>
/// <param name="Columns">Which of the asked columns it is known to use. Null when no columns were asked for.</param>
/// <param name="UnknownColumns">Whether it may use the asked columns, because nobody knows all that it uses.</param>
public record AssetUsage(
    Guid AssetId, Guid DependsOnId, IReadOnlyList<UsedColumn>? Columns = null, bool UnknownColumns = false);

public record AssetColumnName(Guid AssetId, string Name);

/// <param name="Usages">Which dependent uses which of the given assets.</param>
/// <param name="MissingColumns">Asked columns that the catalog does not know.</param>
public record DependentSearchResponse(
    IReadOnlyList<AssetResponse> Dependents,
    IReadOnlyList<AssetUsage> Usages,
    IReadOnlyList<Guid> MissingAssetIds,
    IReadOnlyList<AssetColumnName> MissingColumns);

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
        var table = await db.Assets.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id);
        if (table is null)
        {
            return NotFound();
        }

        var statistics = await db.QueryStatistics.AsNoTracking().SingleOrDefaultAsync(s => s.Database == table.ImportedFrom);
        var observed = (await db.ObservedColumns.AsNoTracking().Where(c => c.DependsOnId == id).ToListAsync())
            .ToLookup(c => c.AssetId);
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

        IEnumerable<ColumnUser> UsersOf(string column) =>
            from user in users
            let seen = observed[user.Asset.Id].FirstOrDefault(c => c.Name == column)
            let isKnown = user.Columns?.Contains(column) == true
            where isKnown || seen is not null
            select new ColumnUser(user.Asset.Id, user.Asset.Name, isKnown ? null : seen!.LastSeenAt);

        return new AssetColumnsResponse(
            [.. columns.Select(c => new ColumnResponse(c.Name, c.DataType, [.. UsersOf(c.Name)]))],
            // Without columns from the structure or from queries, or with a query such as "SELECT *".
            [.. users
                .Where(u => AssetDependency.HasUnknownColumns(u.Columns, [.. observed[u.Asset.Id]]))
                .Select(u => u.Asset)],
            statistics?.Since,
            statistics?.TakenAt);
    }

    /// <summary>Finds every asset that directly uses, or may use, at least one of the given assets or columns.</summary>
    [Authorize(Policy = ClientPermissions.UserOrReadImpact)]
    [HttpPost("dependents/search")]
    public async Task<ActionResult<DependentSearchResponse>> SearchDependents(DependentSearchRequest request)
    {
        if (request.Columns?.Any(c => c is null) == true)
        {
            return BadRequest();
        }

        var assetIds = request.AssetIds.Distinct().ToArray();
        var askedColumns = (request.Columns ?? [])
            .Where(c => assetIds.Contains(c.AssetId!.Value))
            .GroupBy(c => c.AssetId!.Value)
            .ToDictionary(g => g.Key, g => g.SelectMany(c => c.Names).ToHashSet());
        var limitedIds = askedColumns.Keys.ToArray();

        var existingIds = await db.Assets
            .Where(a => assetIds.Contains(a.Id))
            .Select(a => a.Id)
            .ToListAsync();
        var usages = await db.AssetDependencies
            .Where(d => assetIds.Contains(d.DependsOnId) && !limitedIds.Contains(d.DependsOnId))
            .Select(d => new AssetUsage(d.AssetId, d.DependsOnId, null, false))
            .ToListAsync();
        var missingColumns = new List<AssetColumnName>();
        if (limitedIds.Length > 0)
        {
            usages.AddRange(await FindColumnUsages(askedColumns));
            var known = (await db.AssetColumns
                .Where(c => limitedIds.Contains(c.AssetId))
                .Select(c => new AssetColumnName(c.AssetId, c.Name))
                .ToListAsync()).ToHashSet();
            missingColumns = [.. askedColumns
                .Where(asked => existingIds.Contains(asked.Key))
                .SelectMany(asked => asked.Value.Order(StringComparer.Ordinal), (asked, name) => new AssetColumnName(asked.Key, name))
                .Where(column => !known.Contains(column))];
        }

        var dependentIds = usages.Select(u => u.AssetId).Distinct().ToArray();
        var dependents = await db.Assets
            .Where(a => dependentIds.Contains(a.Id))
            .OrderBy(a => a.NormalizedName)
            .ThenBy(a => a.Id)
            .Select(a => new AssetResponse(a.Id, a.Name, a.Type, a.OwnerTeam, a.ManagedByClientId))
            .ToListAsync();

        return new DependentSearchResponse(
            dependents, usages, assetIds.Except(existingIds).ToList(), missingColumns);
    }

    /// <summary>Leaves out only who is known to use other columns. Who is not known may use the asked ones.</summary>
    private async Task<IEnumerable<AssetUsage>> FindColumnUsages(Dictionary<Guid, HashSet<string>> asked)
    {
        var tableIds = asked.Keys.ToArray();
        var observed = (await db.ObservedColumns.AsNoTracking().Where(c => tableIds.Contains(c.DependsOnId)).ToListAsync())
            .ToLookup(c => (c.AssetId, c.DependsOnId));
        var dependencies = await db.AssetDependencies.AsNoTracking()
            .Where(d => tableIds.Contains(d.DependsOnId))
            .ToListAsync();

        return
            from dependency in dependencies
            let seen = observed[(dependency.AssetId, dependency.DependsOnId)].ToArray()
            let columns = (
                from name in asked[dependency.DependsOnId].Order(StringComparer.Ordinal)
                let query = seen.FirstOrDefault(c => c.Name == name)
                let isKnown = dependency.Columns?.Contains(name) == true
                where isKnown || query is not null
                select new UsedColumn(name, isKnown ? null : query!.LastSeenAt)).ToArray()
            let unknown = AssetDependency.HasUnknownColumns(dependency.Columns, seen)
            where columns.Length > 0 || unknown
            select new AssetUsage(dependency.AssetId, dependency.DependsOnId, columns, unknown);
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
