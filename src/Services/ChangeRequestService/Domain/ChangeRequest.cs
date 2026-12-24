namespace ChangeGuard.ChangeRequestService.Domain;

public enum ChangeRequestStatus
{
    Draft
}

public class ChangeRequest
{
    private readonly List<ChangeRequestAsset> _assets = [];

    public const int TitleMaxLength = 200;
    public const int ReasonMaxLength = 2000;

    public Guid Id { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Reason { get; private set; } = string.Empty;
    public Guid OwnerId { get; private set; }
    public string OwnerEmail { get; private set; } = string.Empty;
    public ChangeRequestStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public IReadOnlyCollection<ChangeRequestAsset> Assets => _assets;

    private ChangeRequest()
    {
    }

    public ChangeRequest(string title, string reason, Guid ownerId, string ownerEmail)
    {
        Id = Guid.CreateVersion7();
        Title = title.Trim();
        Reason = reason.Trim();
        OwnerId = ownerId;
        OwnerEmail = ownerEmail;
        Status = ChangeRequestStatus.Draft;
        CreatedAt = DateTimeOffset.UtcNow;
        UpdatedAt = CreatedAt;
    }

    public void Update(string title, string reason)
    {
        Title = title.Trim();
        Reason = reason.Trim();
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public bool HasAsset(Guid assetId) => _assets.Any(a => a.AssetId == assetId);

    public void AddAsset(Guid assetId, string name, string type)
    {
        if (HasAsset(assetId))
        {
            return;
        }

        _assets.Add(new ChangeRequestAsset(assetId, name, type));
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void RemoveAsset(Guid assetId)
    {
        if (_assets.RemoveAll(a => a.AssetId == assetId) > 0)
        {
            UpdatedAt = DateTimeOffset.UtcNow;
        }
    }
}
