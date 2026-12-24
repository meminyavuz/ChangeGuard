namespace ChangeGuard.ApprovalService.Domain;

public enum DecisionOutcome
{
    Approved,
    Rejected
}

public class ApprovalDecision(Guid approverId, string approverEmail, DecisionOutcome outcome, string? comment)
{
    public const int CommentMaxLength = 1000;

    public Guid ApprovalId { get; private set; }
    public Guid ApproverId { get; private set; } = approverId;
    public string ApproverEmail { get; private set; } = approverEmail;
    public DecisionOutcome Outcome { get; private set; } = outcome;
    public string? Comment { get; private set; } = comment;
    public DateTimeOffset DecidedAt { get; private set; } = DateTimeOffset.UtcNow;
}
