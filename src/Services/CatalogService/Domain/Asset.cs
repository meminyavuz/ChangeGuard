namespace ChangeGuard.CatalogService.Domain;

public enum AssetType
{
    Service,
    Database,
    Table,
    Report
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
        NormalizedName = Name.ToUpperInvariant();
        Type = type;
        OwnerTeam = ownerTeam.Trim();
    }
}
