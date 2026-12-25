namespace ChangeGuard.CatalogService.Domain;

/// <summary>A column of a table or a view. The name keeps its case, because databases can tell the cases apart.</summary>
public class AssetColumn
{
    public const int NameMaxLength = 63;
    public const int DataTypeMaxLength = 200;

    public Guid AssetId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public int Position { get; set; }

    private AssetColumn()
    {
    }

    public AssetColumn(Guid assetId, string name, string dataType, int position)
    {
        AssetId = assetId;
        Name = name;
        DataType = dataType;
        Position = position;
    }
}
