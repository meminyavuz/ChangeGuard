namespace ChangeGuard.ApprovalService.Domain;

/// <summary>Published as "approval.started".</summary>
public record ApprovalStarted(
    Guid ChangeRequestId, string Title, Guid RequesterId, RiskLevel Risk, IReadOnlyList<string> AffectedTeams);

/// <summary>Published as "approval.completed".</summary>
public record ApprovalCompleted(
    Guid ChangeRequestId, string Title, Guid RequesterId, ApprovalStatus Status, IReadOnlyList<string> AffectedTeams);
