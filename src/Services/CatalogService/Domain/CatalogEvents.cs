namespace ChangeGuard.CatalogService.Domain;

public record AssetValues(string Name, AssetType Type, string OwnerTeam);

/// <summary>Published as "asset.created" and "asset.deleted".</summary>
public record AssetEvent(Guid AssetId, string Name, AssetType Type, string OwnerTeam);

/// <summary>Published as "asset.updated".</summary>
public record AssetUpdated(Guid AssetId, string Name, AssetType Type, string OwnerTeam, AssetValues Previous);

/// <summary>Published as "dependency.added" and "dependency.removed".</summary>
public record DependencyEvent(Guid AssetId, string AssetName, Guid DependsOnId, string DependsOnName);
