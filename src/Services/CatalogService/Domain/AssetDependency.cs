namespace ChangeGuard.CatalogService.Domain;

/// <summary>The asset <see cref="AssetId"/> uses the asset <see cref="DependsOnId"/>.</summary>
public class AssetDependency
{
    public Guid AssetId { get; private set; }
    public Guid DependsOnId { get; private set; }

    /// <summary>Whether a program declared it. A program must not remove what an admin added.</summary>
    public bool DeclaredByClient { get; private set; }

    private AssetDependency()
    {
    }

    /// <summary>A dependency declared by the program that manages the asset.</summary>
    public AssetDependency(Guid assetId, Guid dependsOnId)
    {
        AssetId = assetId;
        DependsOnId = dependsOnId;
        DeclaredByClient = true;
    }
}
