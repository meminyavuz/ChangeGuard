namespace ChangeGuard.CatalogService.Domain;

public enum AssetType
{
    Service,
    Database,
    Table,

    /// <summary>A saved query of a database that is read like a table.</summary>
    View,
    Report,
    Queue,

    /// <summary>A service of another company.</summary>
    ExternalApi,

    /// <summary>A program that people use, such as a website or a mobile app.</summary>
    Application,

    /// <summary>A file that systems exchange.</summary>
    File
}

public class Asset
{
    public const int NameMaxLength = 200;
    public const int OwnerTeamMaxLength = 100;

    public Guid Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string NormalizedName { get; private set; } = string.Empty;
    public AssetType Type { get; private set; }
    public string OwnerTeam { get; private set; } = string.Empty;

    /// <summary>The program that keeps this asset up to date, or null when admins do it by hand.</summary>
    public Guid? ManagedByClientId { get; private set; }

    /// <summary>The database that the table or view was imported from.</summary>
    public string? ImportedFrom { get; private set; }

    /// <summary>Schema and name in that database, for example "public.Customers". The catalog can use another name.</summary>
    public string? ImportedAs { get; private set; }

    private Asset()
    {
    }

    public Asset(string name, AssetType type, string ownerTeam)
    {
        Id = Guid.CreateVersion7();
        Update(name, type, ownerTeam);
    }

    public void Update(string name, AssetType type, string ownerTeam)
    {
        Name = name.Trim();
        NormalizedName = Normalize(name);
        Type = type;
        OwnerTeam = ownerTeam.Trim();
    }

    public void HandOverTo(Guid? clientId) => ManagedByClientId = clientId;

    public void MarkAsImported(string database, string name)
    {
        ImportedFrom = database;
        ImportedAs = name;
    }

    public static string Normalize(string name) => name.Trim().ToUpperInvariant();
}
