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

    /// <summary>
    /// The columns that the structure of the database shows, sorted by name. Null when they are not known,
    /// which is not the same as none. What queries showed is in <see cref="ObservedColumn"/>.
    /// </summary>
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

    /// <summary>The queries of a service showed it. Only an admin removes it.</summary>
    public static AssetDependency Observed(Guid assetId, Guid dependsOnId) => new()
    {
        AssetId = assetId,
        DependsOnId = dependsOnId
    };

    public static AssetDependency FromDatabase(Guid assetId, Guid dependsOnId, string[]? columns) => new()
    {
        AssetId = assetId,
        DependsOnId = dependsOnId,
        ImportedFromDatabase = true,
        Columns = columns
    };

    /// <summary>The queries showed it too, so it must stay when the program does not list it anymore.</summary>
    public void KeepAfterSync() => DeclaredByClient = false;

    /// <summary>Whether it may use more columns than the known ones.</summary>
    /// <param name="columns">What the structure of the database shows.</param>
    /// <param name="observed">What the queries showed.</param>
    public static bool HasUnknownColumns(string[]? columns, IReadOnlyCollection<ObservedColumn> observed) =>
        columns is null && observed.Count == 0 || observed.Any(c => c.Name == ObservedColumn.Unknown);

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
