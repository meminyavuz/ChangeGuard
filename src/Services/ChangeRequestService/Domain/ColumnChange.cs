namespace ChangeGuard.ChangeRequestService.Domain;

public enum ColumnChangeKind
{
    Delete,
    Rename,
    ChangeType
}

/// <summary>What happens to one column. The name and the data type are the ones from before the change.</summary>
/// <param name="NewValue">The new name or the new data type. Null when the column is deleted.</param>
public record ColumnChange(string Name, string DataType, ColumnChangeKind Kind, string? NewValue)
{
    public const int NameMaxLength = 63;
    public const int DataTypeMaxLength = 200;
}
