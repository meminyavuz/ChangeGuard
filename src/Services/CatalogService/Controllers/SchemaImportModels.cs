using System.ComponentModel.DataAnnotations;
using ChangeGuard.CatalogService.Domain;

namespace ChangeGuard.CatalogService.Controllers;

public enum RelationType
{
    Table,
    View
}

public record ImportedColumn(
    [Required, StringLength(AssetColumn.NameMaxLength)] string Name,
    [Required, StringLength(AssetColumn.DataTypeMaxLength)] string DataType);

/// <param name="OwnerTeam">Needed when the catalog does not know the table yet. Otherwise the catalog keeps its team.</param>
public record ImportedRelation(
    [Required, StringLength(63)] string Schema,
    [Required, StringLength(63)] string Name,
    [Required] RelationType? Type,
    [Required, MaxLength(1600)] ImportedColumn[] Columns,
    [StringLength(Asset.OwnerTeamMaxLength)] string? OwnerTeam);

/// <summary>A foreign key, or a view that reads something.</summary>
/// <param name="Columns">The used columns, or null when they are not known.</param>
public record ImportedUsage(
    [Required] string Schema,
    [Required] string Name,
    [Required] string UsesSchema,
    [Required] string UsesName,
    [MaxLength(1600)] string[]? Columns);

/// <summary>The structure of one PostgreSQL database, as src/Web/src/postgres-schema.sql writes it.</summary>
public record SchemaImportRequest(
    [Required, StringLength(63)] string Database,
    [Required, MinLength(1), MaxLength(5000)] ImportedRelation[] Relations,
    [Required, MaxLength(50_000)] ImportedUsage[] Usages);

public record NewRelation(string Schema, string Table, string Name, AssetType Type, int ColumnCount);

/// <param name="Missing">Imported earlier, but not in the database anymore. They stay in the catalog.</param>
public record SchemaImportResponse(
    IReadOnlyList<NewRelation> Created,
    IReadOnlyList<ChangedRelation> Changed,
    int UnchangedCount,
    IReadOnlyList<AssetResponse> Missing,
    int AddedDependencies,
    int UpdatedDependencies,
    int RemovedDependencies)
{
    internal bool HasChanges =>
        Created.Count + Changed.Count + AddedDependencies + UpdatedDependencies + RemovedDependencies > 0;
}
