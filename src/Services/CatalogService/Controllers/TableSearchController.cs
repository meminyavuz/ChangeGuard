using System.ComponentModel.DataAnnotations;
using ChangeGuard.Authentication;
using ChangeGuard.CatalogService.Domain;
using ChangeGuard.CatalogService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.CatalogService.Controllers;

/// <param name="Schema">Null when the program does not know it. Then the table is searched in every schema.</param>
public record TableName(
    [StringLength(63)] string? Schema,
    [Required, StringLength(63)] string Name);

public record TableSearchRequest(
    [Required, StringLength(63)] string Database,
    [Required, MinLength(1), MaxLength(500)] TableName[] Tables);

/// <param name="Assets">Empty when the catalog does not know the table. Several when the schema is not clear.</param>
public record FoundTable(string? Schema, string Name, IReadOnlyList<AssetResponse> Assets);

/// <summary>For the Impact Service, when a program asks it about tables that it only knows by name.</summary>
[ApiController]
[Authorize(Policy = ClientPermissions.ReadImpact)]
[Route("api/assets/tables/search")]
public class TableSearchController(CatalogDbContext db) : ControllerBase
{
    /// <summary>Answers in the order of the question.</summary>
    [HttpPost]
    public async Task<ActionResult<List<FoundTable>>> Search(TableSearchRequest request)
    {
        if (request.Tables.Any(t => t is null))
        {
            return BadRequest();
        }

        var prefix = $"{request.Database}.".ToUpperInvariant();
        var candidates = await db.Assets.AsNoTracking()
            .Where(a => a.Type == AssetType.Table || a.Type == AssetType.View)
            .Where(a => a.ImportedFrom == request.Database
                || (a.ImportedFrom == null && a.NormalizedName.StartsWith(prefix)))
            .OrderBy(a => a.NormalizedName)
            .ThenBy(a => a.Id)
            .ToListAsync();

        return request.Tables
            .Select(table => new FoundTable(table.Schema, table.Name,
                [.. candidates
                    .Where(a => a.ImportedAs is not null
                        ? IsSame(a.ImportedAs, table.Schema, table.Name)
                        : IsNamedByHand(a.NormalizedName[prefix.Length..], table))
                    .Select(a => new AssetResponse(a.Id, a.Name, a.Type, a.OwnerTeam, a.ManagedByClientId))]))
            .ToList();
    }

    private static bool IsSame(string qualifiedName, string? schema, string name) =>
        schema is null ? qualifiedName.EndsWith($".{name}", StringComparison.Ordinal) : qualifiedName == $"{schema}.{name}";

    /// <summary>An admin can write "shop.Orders" or "shop.billing.Invoices", the names that an import gives.</summary>
    private static bool IsNamedByHand(string rest, TableName table)
    {
        var (schema, name) = (table.Schema?.ToUpperInvariant(), table.Name.ToUpperInvariant());
        return IsSame(rest, schema, name) || (schema is null or "PUBLIC" && rest == name);
    }
}
