using System.ComponentModel.DataAnnotations;
using ChangeGuard.CatalogService.Domain;

namespace ChangeGuard.CatalogService.Controllers;

/// <param name="Unknown">Whether a query also uses columns that it does not name, such as "SELECT *".</param>
public record ObservedUsage(
    [Required, StringLength(63)] string User,
    [Required, StringLength(63)] string Schema,
    [Required, StringLength(63)] string Name,
    [Required, MaxLength(1600)] string[] Columns,
    bool Unknown);

public record NewService(
    [Required, StringLength(Asset.NameMaxLength)] string Name,
    [Required, StringLength(Asset.OwnerTeamMaxLength)] string OwnerTeam);

/// <summary>Which service a database user is. Without an asset and a new service it is not a service.</summary>
public record UserDecision([Required, StringLength(63)] string Name, Guid? AssetId, NewService? NewService);

/// <summary>The query statistics of one database, as src/Web/src/postgres-queries.sql writes them.</summary>
/// <param name="Users">Needed for every user of a known table, but not for the preview.</param>
public record UsageImportRequest(
    [Required, StringLength(63)] string Database,
    DateTimeOffset? Since,
    [Required] DateTimeOffset? TakenAt,
    [Required, MaxLength(50_000)] ObservedUsage[] Usages,
    [MaxLength(5000)] UserDecision[]? Users);

public record UsedTable(Guid AssetId, string Name, IReadOnlyList<string> Columns, bool Unknown);

/// <param name="IsDecided">Whether an earlier import decided what the user is.</param>
/// <param name="Service">The decision, or null when it is not a service.</param>
/// <param name="Suggestion">A service with a similar name, when nothing was decided yet.</param>
public record ObservedUser(
    string Name, bool IsDecided, AssetName? Service, AssetName? Suggestion, IReadOnlyList<UsedTable> Tables);

/// <param name="Databases">The databases whose tables are in the catalog.</param>
/// <param name="MissingTables">Used tables that are not in the catalog. They are left out.</param>
public record UsageImportPreview(
    IReadOnlyList<string> Databases, IReadOnlyList<ObservedUser> Users, IReadOnlyList<string> MissingTables);

public record UsageImportResponse(int AddedDependencies, int AddedColumns, IReadOnlyList<AssetName> Services);
