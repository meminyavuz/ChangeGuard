namespace ChangeGuard.CatalogService.Domain;

/// <summary>What a user of a database stands for: a service, or null when it is not one, such as an administrator.</summary>
public class DatabaseUser
{
    public string Database { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public Guid? AssetId { get; set; }

    private DatabaseUser()
    {
    }

    public DatabaseUser(string database, string name, Guid? assetId)
    {
        Database = database;
        Name = name;
        AssetId = assetId;
    }
}

/// <summary>A column that appeared in the queries of a service. It stays when it is not seen anymore, with its old date.</summary>
public class ObservedColumn
{
    /// <summary>Stands for a query that does not name its columns, such as "SELECT *".</summary>
    public const string Unknown = "";

    public Guid AssetId { get; private set; }
    public Guid DependsOnId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public DateTimeOffset LastSeenAt { get; private set; }

    private ObservedColumn()
    {
    }

    public ObservedColumn(Guid assetId, Guid dependsOnId, string name, DateTimeOffset lastSeenAt)
    {
        AssetId = assetId;
        DependsOnId = dependsOnId;
        Name = name;
        LastSeenAt = lastSeenAt;
    }

    /// <summary>An older file must not turn the date back.</summary>
    public void SeenAt(DateTimeOffset time) => LastSeenAt = time > LastSeenAt ? time : LastSeenAt;
}

/// <summary>The period of the newest query statistics of a database.</summary>
public class QueryStatistics
{
    public string Database { get; private set; } = string.Empty;
    public DateTimeOffset? Since { get; private set; }
    public DateTimeOffset TakenAt { get; private set; }

    private QueryStatistics()
    {
    }

    public QueryStatistics(string database, DateTimeOffset? since, DateTimeOffset takenAt)
    {
        Database = database;
        Renew(since, takenAt);
    }

    public void Renew(DateTimeOffset? since, DateTimeOffset takenAt)
    {
        if (takenAt >= TakenAt)
        {
            (Since, TakenAt) = (since, takenAt);
        }
    }
}
