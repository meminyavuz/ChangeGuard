namespace ChangeGuard.ChangeRequestService.Domain;

public enum ChangeRequestStatus
{
    Draft,
    Submitted,
    Cancelled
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
    public DateTimeOffset? SubmittedAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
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
        EnsureDraft();
        Title = title.Trim();
        Reason = reason.Trim();
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public bool HasAsset(Guid assetId) => _assets.Any(a => a.AssetId == assetId);

    public void AddAsset(Guid assetId, string name, string type)
    {
        EnsureDraft();
        if (HasAsset(assetId))
        {
            return;
        }

        _assets.Add(new ChangeRequestAsset(assetId, name, type));
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void ChangeColumns(Guid assetId, IReadOnlyList<ColumnChange> changes)
    {
        EnsureDraft();
        _assets.Single(a => a.AssetId == assetId).ColumnChanges = changes;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void RemoveAsset(Guid assetId)
    {
        EnsureDraft();
        if (_assets.RemoveAll(a => a.AssetId == assetId) > 0)
        {
            UpdatedAt = DateTimeOffset.UtcNow;
        }
    }

    public void Submit()
    {
        EnsureDraft();
        if (_assets.Count == 0)
        {
            throw new InvalidStateException("A change request needs at least one asset.");
        }

        Status = ChangeRequestStatus.Submitted;
        SubmittedAt = DateTimeOffset.UtcNow;
        UpdatedAt = SubmittedAt.Value;
    }

    public void Cancel()
    {
        if (Status == ChangeRequestStatus.Cancelled)
        {
            throw new InvalidStateException("The change request is already cancelled.");
        }

        Status = ChangeRequestStatus.Cancelled;
        CancelledAt = DateTimeOffset.UtcNow;
        UpdatedAt = CancelledAt.Value;
    }

    private void EnsureDraft()
    {
        if (Status != ChangeRequestStatus.Draft)
        {
            throw new InvalidStateException("Only a draft can be changed or submitted.");
        }
    }
}
