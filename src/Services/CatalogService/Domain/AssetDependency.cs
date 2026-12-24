namespace ChangeGuard.CatalogService.Domain;

/// <summary>The asset <see cref="AssetId"/> uses the asset <see cref="DependsOnId"/>.</summary>
public class AssetDependency
{
    public Guid AssetId { get; private set; }
    public Guid DependsOnId { get; private set; }
}
