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
    Pending,
    Approved,
    Rejected
}

/// <param name="LastSeenAt">When its queries were last seen to use it. Null when the structure of the database says so.</param>
public record UsedColumn(string Name, DateTimeOffset? LastSeenAt);

/// <summary>Which changed columns of an asset are used.</summary>
/// <param name="Unknown">Whether it may use all of them, because nobody knows all the columns that it uses.</param>
public record ColumnUsage(Guid AssetId, IReadOnlyList<UsedColumn> Columns, bool Unknown);

/// <param name="Uses">The changed and affected assets that it uses directly. Null in approvals from before it was saved.</param>
/// <param name="ColumnUsages">Null in approvals from before column changes existed.</param>
public record AffectedAsset(
    Guid Id,
    string Name,
    string Type,
    string OwnerTeam,
    int Level,
    IReadOnlyList<Guid>? Uses = null,
    IReadOnlyList<ColumnUsage>? ColumnUsages = null);

public record MissingAsset(Guid Id, string Name, string Type);

public record MissingColumn(Guid AssetId, string AssetName, string Name);

/// <param name="Count">How many teams or assets it is about. Null when it is about the change itself.</param>
public record RiskReason(string Kind, int? Count, int Points);

/// <summary>The impact as it was when the approval started. It never changes afterwards.</summary>
/// <param name="MissingColumns">Null in approvals from before column changes existed.</param>
/// <param name="Reasons">Why the score is what it is. Null in approvals from before the score existed.</param>
public record ImpactSnapshot(
    int AffectedAssetCount,
    int AffectedTeamCount,
    IReadOnlyList<AffectedAsset> AffectedAssets,
    IReadOnlyList<MissingAsset> MissingAssets,
    IReadOnlyList<MissingColumn>? MissingColumns = null,
    IReadOnlyList<RiskReason>? Reasons = null);

public class Approval
{
    private readonly List<ApprovalDecision> _decisions = [];

    public Guid Id { get; private set; }
    public Guid ChangeRequestId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public Guid RequesterId { get; private set; }
    public string RequesterEmail { get; private set; } = string.Empty;
    public RiskLevel Risk { get; private set; }

    /// <summary>Null when something was missing, and in approvals from before the score existed.</summary>
    public int? Score { get; private set; }

    public int RequiredApprovals { get; private set; }
    public int ApprovalCount { get; private set; }
    public ApprovalStatus Status { get; private set; }
    public Guid StartedById { get; private set; }
    public string StartedByEmail { get; private set; } = string.Empty;
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public ImpactSnapshot Impact { get; private set; } = null!;
    public IReadOnlyCollection<ApprovalDecision> Decisions => _decisions;

    private Approval()
    {
    }

    public Approval(
        Guid changeRequestId, string title, Guid requesterId, string requesterEmail,
        RiskLevel risk, int? score, ImpactSnapshot impact, Guid startedById, string startedByEmail)
    {
        Id = Guid.CreateVersion7();
        ChangeRequestId = changeRequestId;
        Title = title;
        RequesterId = requesterId;
        RequesterEmail = requesterEmail;
        Risk = risk;
        Score = score;
        RequiredApprovals = risk is RiskLevel.Low or RiskLevel.Medium ? 1 : 2;
        Status = ApprovalStatus.Pending;
        Impact = impact;
        StartedById = startedById;
        StartedByEmail = startedByEmail;
        StartedAt = DateTimeOffset.UtcNow;
    }

    public IReadOnlyList<string> AffectedTeams =>
        [.. Impact.AffectedAssets.Select(a => a.OwnerTeam).Distinct(StringComparer.OrdinalIgnoreCase)];

    public void Approve(Guid approverId, string approverEmail, string? comment)
    {
        AddDecision(approverId, approverEmail, DecisionOutcome.Approved, comment);
        ApprovalCount++;
        if (ApprovalCount >= RequiredApprovals)
        {
            Complete(ApprovalStatus.Approved);
        }
    }

    public void Reject(Guid approverId, string approverEmail, string reason)
    {
        AddDecision(approverId, approverEmail, DecisionOutcome.Rejected, reason);
        Complete(ApprovalStatus.Rejected);
    }

    private void AddDecision(Guid approverId, string approverEmail, DecisionOutcome outcome, string? comment)
    {
        if (approverId == RequesterId)
        {
            throw new InvalidStateException("The requester cannot decide on their own change request.");
        }

        if (Status != ApprovalStatus.Pending)
        {
            throw new InvalidStateException("The result is final.");
        }

        if (_decisions.Any(d => d.ApproverId == approverId))
        {
            throw new InvalidStateException("You have already decided on this change request.");
        }

        comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        _decisions.Add(new ApprovalDecision(approverId, approverEmail, outcome, comment));
    }

    private void Complete(ApprovalStatus status)
    {
        Status = status;
        CompletedAt = DateTimeOffset.UtcNow;
    }
}
