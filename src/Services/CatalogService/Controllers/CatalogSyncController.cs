using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ChangeGuard.Authentication;
using ChangeGuard.CatalogService.Domain;
using ChangeGuard.CatalogService.Infrastructure.Persistence;
using ChangeGuard.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.CatalogService.Controllers;

public record AssetReference(
    [Required] AssetType? Type,
    [Required, StringLength(Asset.NameMaxLength)] string Name);

/// <param name="Uses">Everything the asset uses. Required, because an empty list removes every dependency.</param>
public record CatalogSyncRequest(
    [Required, StringLength(Asset.NameMaxLength)] string Name,
    [Required] AssetType? Type,
    [Required, StringLength(Asset.OwnerTeamMaxLength)] string OwnerTeam,
    [Required, MaxLength(500)] AssetReference[] Uses);

/// <param name="Missing">Used assets that are not in the catalog. Nothing is removed while there are any.</param>
public record CatalogSyncResponse(Guid AssetId, int Added, int Removed, IReadOnlyList<AssetReference> Missing);

/// <summary>Lets a program, such as a build pipeline, describe one asset and what it uses.</summary>
[ApiController]
[Authorize(Policy = ClientPermissions.SyncCatalog)]
[Route("api/catalog-sync")]
public class CatalogSyncController(CatalogDbContext db) : ControllerBase
{
    private Guid ClientId => Guid.Parse(User.FindFirstValue("sub")!);

    [HttpPut]
    public async Task<ActionResult<CatalogSyncResponse>> Sync(CatalogSyncRequest request)
    {
        var self = (Type: request.Type!.Value, Name: Asset.Normalize(request.Name));
        if (request.Uses.Any(u => u is null || (u.Type!.Value, Asset.Normalize(u.Name)) == self))
        {
            ModelState.AddModelError(nameof(request.Uses), "An entry is empty or names the asset itself.");
            return ValidationProblem(ModelState);
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        // Locking the asset makes simultaneous syncs wait for each other, so their lists are not mixed.
        var asset = (await db.Assets
            .FromSql(
                $"""
                SELECT * FROM "Assets"
                WHERE "Type" = {self.Type.ToString()} AND "NormalizedName" = {self.Name} FOR UPDATE
                """)
            .ToListAsync())
            .SingleOrDefault();
        if (asset is not null && asset.ManagedByClientId != ClientId)
        {
            return ConflictProblem(
                "This asset is not managed by this client. An admin can hand it over with PUT /api/assets/{id}/client/{clientId}.");
        }

        asset = Save(asset, request);
        var (added, removed, missing) = await UpdateDependenciesAsync(asset, request.Uses);
        try
        {
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation
        })
        {
            return ConflictProblem("The catalog was changed at the same time. Try again.");
        }

        return new CatalogSyncResponse(asset.Id, added, removed, missing);
    }

    private Asset Save(Asset? asset, CatalogSyncRequest request)
    {
        if (asset is null)
        {
            asset = new Asset(request.Name, request.Type!.Value, request.OwnerTeam);
            asset.HandOverTo(ClientId);
            db.Assets.Add(asset);
            db.AddEvent("asset.created", User.ToEventActor(), new AssetEvent(
                asset.Id, asset.Name, asset.Type, asset.OwnerTeam));
            return asset;
        }

        var previous = new AssetValues(asset.Name, asset.Type, asset.OwnerTeam);
        asset.Update(request.Name, request.Type!.Value, request.OwnerTeam);
        if (new AssetValues(asset.Name, asset.Type, asset.OwnerTeam) != previous)
        {
            db.AddEvent("asset.updated", User.ToEventActor(), new AssetUpdated(
                asset.Id, asset.Name, asset.Type, asset.OwnerTeam, previous));
        }

        return asset;
    }

    private async Task<(int Added, int Removed, List<AssetReference> Missing)> UpdateDependenciesAsync(
        Asset asset, AssetReference[] uses)
    {
        var references = uses.DistinctBy(u => (u.Type, Asset.Normalize(u.Name))).ToList();
        var names = references.Select(u => Asset.Normalize(u.Name)).ToList();
        var known = (await db.Assets
            .Where(a => names.Contains(a.NormalizedName))
            .Select(a => new { a.Id, a.Name, a.Type, a.NormalizedName })
            .ToListAsync())
            .ToDictionary(a => ((AssetType?)a.Type, a.NormalizedName));

        var missing = references.Where(u => !known.ContainsKey((u.Type, Asset.Normalize(u.Name)))).ToList();
        var used = references.Except(missing).Select(u => known[(u.Type, Asset.Normalize(u.Name))]).ToList();
        var current = await db.AssetDependencies.Where(d => d.AssetId == asset.Id).ToListAsync();

        var added = used.ExceptBy(current.Select(d => d.DependsOnId), a => a.Id).ToList();
        foreach (var target in added)
        {
            db.AssetDependencies.Add(new AssetDependency(asset.Id, target.Id));
            AddEvent("dependency.added", asset, target.Id, target.Name);
        }

        if (missing.Count > 0)
        {
            // A missing asset may only have been renamed. Forgetting its dependents would hide a risk.
            return (added.Count, 0, missing);
        }

        var removed = current
            .Where(d => d.DeclaredByClient)
            .ExceptBy(used.Select(a => a.Id), d => d.DependsOnId)
            .ToList();
        var removedIds = removed.Select(d => d.DependsOnId).ToList();
        var removedNames = await db.Assets
            .Where(a => removedIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Name);
        foreach (var dependency in removed)
        {
            db.AssetDependencies.Remove(dependency);
            AddEvent("dependency.removed", asset, dependency.DependsOnId, removedNames[dependency.DependsOnId]);
        }

        return (added.Count, removed.Count, missing);
    }

    private void AddEvent(string type, Asset asset, Guid dependsOnId, string dependsOnName) =>
        db.AddEvent(type, User.ToEventActor(), new DependencyEvent(asset.Id, asset.Name, dependsOnId, dependsOnName));

    private ObjectResult ConflictProblem(string detail) =>
        Problem(statusCode: StatusCodes.Status409Conflict, detail: detail);
}
