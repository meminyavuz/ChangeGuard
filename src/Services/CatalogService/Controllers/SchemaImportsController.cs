using ChangeGuard.CatalogService.Domain;
using ChangeGuard.CatalogService.Infrastructure.Persistence;
using ChangeGuard.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.CatalogService.Controllers;

/// <summary>Brings the tables, views and columns of a database into the catalog. Assets are never deleted by it.</summary>
[ApiController]
[Authorize(Roles = AssetsController.AdminRole)]
[Route("api/schema-imports")]
public class SchemaImportsController(CatalogDbContext db) : ControllerBase
{
    /// <summary>Shows what the import would do, without doing it.</summary>
    [HttpPost("preview")]
    public async Task<ActionResult<SchemaImportResponse>> Preview(SchemaImportRequest request)
    {
        CheckNames(request);
        return ModelState.IsValid ? await PrepareAsync(request) : ValidationProblem(ModelState);
    }

    [HttpPost]
    public async Task<ActionResult<SchemaImportResponse>> Import(SchemaImportRequest request)
    {
        CheckNames(request);
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var result = await PrepareAsync(request);
        if (db.ChangeTracker.Entries<Asset>().Any(a => a.Entity.OwnerTeam.Length == 0))
        {
            ModelState.AddModelError(nameof(ImportedRelation.OwnerTeam), "Every new table needs an owner team.");
            return ValidationProblem(ModelState);
        }

        if (result.HasChanges)
        {
            // One event for all of it: hundreds of tables would bury everything else in the audit log.
            db.AddEvent("asset.imported", User.ToEventActor(), new AssetsImported(
                request.Database,
                [.. db.ChangeTracker.Entries<Asset>().Where(a => a.State == EntityState.Added)
                    .Select(a => new ImportedAsset(a.Entity.Id, a.Entity.Name))],
                result.Changed, result.AddedDependencies, result.UpdatedDependencies, result.RemovedDependencies));
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation
        })
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                detail: "Another asset already has one of the names, or the catalog was changed at the same time.");
        }

        return result;
    }

    private void CheckNames(SchemaImportRequest request)
    {
        var relations = request.Relations.Where(r => r is not null).ToList();
        // Rare, but PostgreSQL allows "Orders" next to "orders", and in the catalog they would be one name.
        var sameNames = relations
            .GroupBy(r => Asset.Normalize(NameOf(request.Database, r)))
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        if (sameNames.Count > 0)
        {
            ModelState.AddModelError("DuplicateNames", $"More than one table is named {string.Join(", ", sameNames)}.");
        }

        var known = relations.Select(r => (r.Schema, r.Name)).ToHashSet();
        if (relations.Count < request.Relations.Length
            || relations.Any(r => r.Columns.Any(c => c is null) || r.Columns.DistinctBy(c => c.Name).Count() < r.Columns.Length)
            || request.Usages.Any(u => u is null
                || !known.Contains((u.Schema, u.Name))
                || !known.Contains((u.UsesSchema, u.UsesName))
                || (u.Schema, u.Name) == (u.UsesSchema, u.UsesName)))
        {
            ModelState.AddModelError(
                nameof(request.Relations), "An entry is empty or repeated, or a usage names an unknown table.");
        }
    }

    /// <summary>"shop.Customers", or "shop.billing.Invoices" outside the default schema.</summary>
    private static string NameOf(string database, ImportedRelation relation) =>
        relation.Schema == "public" ? $"{database}.{relation.Name}" : $"{database}.{relation.Schema}.{relation.Name}";

    private static AssetType TypeOf(ImportedRelation relation) =>
        relation.Type == RelationType.View ? AssetType.View : AssetType.Table;

    private static string KeyOf(string schema, string name) => $"{schema}.{name}";

    /// <summary>Makes the changes in memory only. Nothing happens until they are saved.</summary>
    private async Task<SchemaImportResponse> PrepareAsync(SchemaImportRequest request)
    {
        var names = request.Relations.Select(r => Asset.Normalize(NameOf(request.Database, r))).ToList();
        var candidates = await db.Assets
            .Where(a => a.ImportedFrom == request.Database || (a.ImportedFrom == null && names.Contains(a.NormalizedName)))
            .ToListAsync();
        // An imported table is found by its name in the database, so an admin can rename it in the catalog.
        var imported = candidates.Where(a => a.ImportedFrom is not null).ToDictionary(a => a.ImportedAs!);
        var byHand = candidates.Where(a => a.ImportedFrom is null).ToDictionary(a => (a.Type, a.NormalizedName));

        var candidateIds = candidates.Select(a => a.Id).ToList();
        var columns = (await db.AssetColumns.Where(c => candidateIds.Contains(c.AssetId)).ToListAsync())
            .ToLookup(c => c.AssetId);

        var assets = new Dictionary<string, Asset>();
        var created = new List<NewRelation>();
        var changed = new List<ChangedRelation>();
        foreach (var relation in request.Relations)
        {
            var (key, type, name) = (KeyOf(relation.Schema, relation.Name), TypeOf(relation), NameOf(request.Database, relation));
            var asset = imported.GetValueOrDefault(key) ?? byHand.GetValueOrDefault((type, Asset.Normalize(name)));
            if (asset is null)
            {
                asset = new Asset(name, type, relation.OwnerTeam ?? "");
                db.Assets.Add(asset);
                AddColumns(asset.Id, relation.Columns, 0);
                created.Add(new NewRelation(relation.Schema, relation.Name, asset.Name, type, relation.Columns.Length));
            }
            else if (Compare(asset, type, columns[asset.Id].ToDictionary(c => c.Name), relation) is { } difference)
            {
                changed.Add(difference);
            }

            asset.MarkAsImported(request.Database, key);
            assets.Add(key, asset);
        }

        var (added, updated, removed) = await PrepareDependenciesAsync(request.Usages, assets);
        var missing = imported.Where(a => !assets.ContainsKey(a.Key)).Select(a => a.Value).OrderBy(a => a.NormalizedName);
        return new SchemaImportResponse(
            created, changed, request.Relations.Length - created.Count - changed.Count,
            [.. missing.Select(a => new AssetResponse(a.Id, a.Name, a.Type, a.OwnerTeam, a.ManagedByClientId))],
            added, updated, removed);
    }

    private void AddColumns(Guid assetId, IEnumerable<ImportedColumn> columns, int position) =>
        db.AssetColumns.AddRange(columns.Select(c => new AssetColumn(assetId, c.Name, c.DataType, position++)));

    private ChangedRelation? Compare(
        Asset asset, AssetType type, Dictionary<string, AssetColumn> current, ImportedRelation relation)
    {
        var added = relation.Columns.Where(c => !current.ContainsKey(c.Name)).ToList();
        var removed = current.Values.ExceptBy(relation.Columns.Select(c => c.Name), c => c.Name).ToList();
        var other = relation.Columns.Where(c => current.TryGetValue(c.Name, out var old) && old.DataType != c.DataType).ToList();
        // PostgreSQL puts new columns at the end.
        AddColumns(asset.Id, added, current.Values.Select(c => c.Position + 1).DefaultIfEmpty().Max());
        db.AssetColumns.RemoveRange(removed);
        other.ForEach(c => current[c.Name].DataType = c.DataType);

        var typeChanged = asset.Type != type;
        if (typeChanged)
        {
            asset.Update(asset.Name, type, asset.OwnerTeam);
        }

        return !typeChanged && added.Count + removed.Count + other.Count == 0
            ? null
            : new ChangedRelation(
                asset.Id, asset.Name, type, typeChanged,
                [.. added.Select(c => c.Name)], [.. removed.Select(c => c.Name)], [.. other.Select(c => c.Name)]);
    }

    private async Task<(int Added, int Updated, int Removed)> PrepareDependenciesAsync(
        ImportedUsage[] usages, Dictionary<string, Asset> assets)
    {
        var assetIds = assets.Values.Select(a => a.Id).ToList();
        var current = (await db.AssetDependencies.Where(d => assetIds.Contains(d.AssetId)).ToListAsync())
            .ToDictionary(d => (d.AssetId, d.DependsOnId));

        var (added, updated) = (0, 0);
        // A table can have several foreign keys to the same table.
        foreach (var usage in usages.GroupBy(u => (
                     From: assets[KeyOf(u.Schema, u.Name)].Id, To: assets[KeyOf(u.UsesSchema, u.UsesName)].Id)))
        {
            var columns = usage.Any(u => u.Columns is null)
                ? null
                : usage.SelectMany(u => u.Columns!).Distinct().Order(StringComparer.Ordinal).ToArray();
            if (!current.Remove(usage.Key, out var dependency))
            {
                db.AssetDependencies.Add(AssetDependency.FromDatabase(usage.Key.From, usage.Key.To, columns));
                added++;
            }
            // What an admin or a program declared can mean more than the database knows, so it stays as it is.
            else if (dependency.ImportedFromDatabase && dependency.ChangeColumns(columns))
            {
                updated++;
            }
        }

        var removed = current.Values.Where(d => d.ImportedFromDatabase).ToList();
        db.AssetDependencies.RemoveRange(removed);
        return (added, updated, removed.Count);
    }
}
