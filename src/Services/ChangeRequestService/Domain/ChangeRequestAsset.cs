namespace ChangeGuard.ChangeRequestService.Domain;

/// <summary>An asset to be changed. Name and type are copied from the Catalog when the asset is added.</summary>
public class ChangeRequestAsset(Guid assetId, string name, string type)
{
    public Guid ChangeRequestId { get; private set; }
    public Guid AssetId { get; private set; } = assetId;
    public string Name { get; private set; } = name;
    public string Type { get; private set; } = type;

    /// <summary>What changes. Empty means that it can be anything, so everything that uses the asset counts.</summary>
    public IReadOnlyList<ColumnChange> ColumnChanges { get; internal set; } = [];
}
