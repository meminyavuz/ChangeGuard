namespace ChangeGuard.CatalogService.Domain;

/// <summary>The asset <see cref="AssetId"/> uses the asset <see cref="DependsOnId"/>.</summary>
public class AssetDependency
{
    public Guid AssetId { get; private set; }
    public Guid DependsOnId { get; private set; }

    /// <summary>Whether a program declared it. A program must not remove what an admin added.</summary>
    public bool DeclaredByClient { get; private set; }

    /// <summary>Whether it comes from the structure of a database, such as a foreign key.</summary>
    public bool ImportedFromDatabase { get; private set; }

    /// <summary>The columns that it uses, sorted by name. Null when they are not known, which is not the same as none.</summary>
    public string[]? Columns { get; private set; }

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

    public static AssetDependency FromDatabase(Guid assetId, Guid dependsOnId, string[]? columns) => new()
    {
        AssetId = assetId,
        DependsOnId = dependsOnId,
        ImportedFromDatabase = true,
        Columns = columns
    };

    /// <returns>Whether anything was different.</returns>
    public bool ChangeColumns(string[]? columns)
    {
        if (Columns is null ? columns is null : columns is not null && Columns.SequenceEqual(columns))
        {
            return false;
        }

        Columns = columns;
        return true;
    }
}
