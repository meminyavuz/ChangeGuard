namespace ChangeGuard.CatalogService.Domain;

public record AssetValues(string Name, AssetType Type, string OwnerTeam);

/// <summary>Published as "asset.created" and "asset.deleted".</summary>
public record AssetEvent(Guid AssetId, string Name, AssetType Type, string OwnerTeam);

/// <summary>Published as "asset.updated".</summary>
public record AssetUpdated(Guid AssetId, string Name, AssetType Type, string OwnerTeam, AssetValues Previous);

/// <summary>Published as "dependency.added" and "dependency.removed".</summary>
public record DependencyEvent(Guid AssetId, string AssetName, Guid DependsOnId, string DependsOnName);

public record ImportedAsset(Guid AssetId, string Name);

/// <summary>What an import changed in a table or view that the catalog already knew.</summary>
/// <param name="ChangedColumns">Columns with another data type.</param>
public record ChangedRelation(
    Guid AssetId,
    string Name,
    AssetType Type,
    bool TypeChanged,
    IReadOnlyList<string> AddedColumns,
    IReadOnlyList<string> RemovedColumns,
    IReadOnlyList<string> ChangedColumns);

/// <summary>Published as "asset.imported", once for a whole database.</summary>
public record AssetsImported(
    string Database,
    IReadOnlyList<ImportedAsset> Created,
    IReadOnlyList<ChangedRelation> Changed,
    int AddedDependencies,
    int UpdatedDependencies,
    int RemovedDependencies);

/// <param name="AssetId">The service, or null when the user is not one.</param>
public record ImportedUser(string Name, Guid? AssetId, string? AssetName);

/// <summary>Published as "dependency.imported", once for the query statistics of a database.</summary>
public record UsagesImported(
    string Database, IReadOnlyList<ImportedUser> Users, int AddedDependencies, int AddedColumns);

/// <summary>Published as "asset.client-changed". The client is null when the asset is managed by hand again.</summary>
public record AssetClientChanged(Guid AssetId, string Name, Guid? ClientId, Guid? PreviousClientId);
