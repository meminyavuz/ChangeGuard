namespace ChangeGuard.ApprovalService.Domain;

public enum RiskLevel
{
    Low,
    Medium,
    High,
    Unknown
}

public enum ApprovalStatus
{
    Pending
}

public record AffectedAsset(Guid Id, string Name, string Type, string OwnerTeam, int Level);

public record MissingAsset(Guid Id, string Name, string Type);

/// <summary>The impact as it was when the approval started. It never changes afterwards.</summary>
public record ImpactSnapshot(
    int AffectedAssetCount,
    int AffectedTeamCount,
    IReadOnlyList<AffectedAsset> AffectedAssets,
    IReadOnlyList<MissingAsset> MissingAssets);

public class Approval
{
    public Guid Id { get; private set; }
    public Guid ChangeRequestId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public Guid RequesterId { get; private set; }
    public string RequesterEmail { get; private set; } = string.Empty;
    public RiskLevel Risk { get; private set; }
    public int RequiredApprovals { get; private set; }
    public ApprovalStatus Status { get; private set; }
    public Guid StartedById { get; private set; }
    public string StartedByEmail { get; private set; } = string.Empty;
    public DateTimeOffset StartedAt { get; private set; }
    public ImpactSnapshot Impact { get; private set; } = null!;

    private Approval()
    {
    }

    public Approval(
        Guid changeRequestId, string title, Guid requesterId, string requesterEmail,
        RiskLevel risk, ImpactSnapshot impact, Guid startedById, string startedByEmail)
    {
        Id = Guid.CreateVersion7();
        ChangeRequestId = changeRequestId;
        Title = title;
        RequesterId = requesterId;
        RequesterEmail = requesterEmail;
        Risk = risk;
        RequiredApprovals = risk is RiskLevel.Low or RiskLevel.Medium ? 1 : 2;
        Status = ApprovalStatus.Pending;
        Impact = impact;
        StartedById = startedById;
        StartedByEmail = startedByEmail;
        StartedAt = DateTimeOffset.UtcNow;
    }
}
