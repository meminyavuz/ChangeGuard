using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ChangeGuard.ApprovalService.Domain;
using ChangeGuard.ApprovalService.Infrastructure.Persistence;
using ChangeGuard.ApprovalService.Infrastructure.Services;
using ChangeGuard.Authentication;
using ChangeGuard.Messaging;
using ChangeGuard.ServiceClients;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.ApprovalService.Controllers;

public record ApproveRequest([StringLength(ApprovalDecision.CommentMaxLength)] string? Comment);

public record RejectRequest([Required, StringLength(ApprovalDecision.CommentMaxLength)] string Reason);

public record DecisionResponse(
    Guid ApproverId, string ApproverEmail, DecisionOutcome Outcome, string? Comment, DateTimeOffset DecidedAt);

public record ApprovalResponse(
    Guid ChangeRequestId,
    string Title,
    Guid RequesterId,
    string RequesterEmail,
    RiskLevel Risk,
    int? Score,
    int RequiredApprovals,
    int ApprovalCount,
    ApprovalStatus Status,
    Guid StartedById,
    string StartedByEmail,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<DecisionResponse> Decisions,
    int AffectedAssetCount,
    int AffectedTeamCount,
    IReadOnlyList<AffectedAsset> AffectedAssets,
    IReadOnlyList<MissingAsset> MissingAssets,
    IReadOnlyList<MissingColumn>? MissingColumns,
    IReadOnlyList<RiskReason>? Reasons);

/// <param name="Status">An <see cref="ApprovalStatus"/>, "NotStarted" or "Cancelled".</param>
public record ApprovalStatusResponse(string Status);

public record ApprovalSummaryResponse(
    Guid ChangeRequestId,
    string Title,
    string RequesterEmail,
    RiskLevel Risk,
    int? Score,
    int RequiredApprovals,
    int ApprovalCount,
    ApprovalStatus Status,
    DateTimeOffset StartedAt);

public record ApprovalPageResponse(
    IReadOnlyList<ApprovalSummaryResponse> Items, int Page, int PageSize, int TotalCount);

[ApiController]
[Route("api")]
public class ApprovalsController(
    ApprovalDbContext db,
    ChangeRequestClient changeRequests,
    ImpactClient impacts,
    ILogger<ApprovalsController> logger) : ControllerBase
{
    private const string ApproverRole = "Approver";

    private Guid UserId => Guid.Parse(User.FindFirstValue("sub")!);
    private string UserEmail => User.FindFirstValue("email")!;

    /// <param name="status">Only approvals with this status.</param>
    /// <param name="changeRequestId">Only approvals of these change requests.</param>
    /// <param name="awaitingMe">Only what the caller can still decide, if they are an approver.</param>
    [HttpGet("approvals")]
    public async Task<ActionResult<ApprovalPageResponse>> List(
        ApprovalStatus? status,
        [FromQuery, MaxLength(100)] Guid[]? changeRequestId,
        bool awaitingMe = false,
        [Range(1, 1_000_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20)
    {
        var query = db.Approvals.Where(a => status == null || a.Status == status);
        if (changeRequestId is { Length: > 0 })
        {
            query = query.Where(a => changeRequestId.Contains(a.ChangeRequestId));
        }

        if (awaitingMe)
        {
            query = query.Where(a => a.Status == ApprovalStatus.Pending
                && a.RequesterId != UserId
                && a.Decisions.All(d => d.ApproverId != UserId));
        }

        var totalCount = await query.CountAsync();
        var items = await query
            .OrderByDescending(a => a.StartedAt)
            .ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new ApprovalSummaryResponse(
                a.ChangeRequestId, a.Title, a.RequesterEmail, a.Risk, a.Score, a.RequiredApprovals, a.ApprovalCount,
                a.Status, a.StartedAt))
            .ToListAsync();

        return new ApprovalPageResponse(items, page, pageSize, totalCount);
    }

    [HttpGet("change-requests/{changeRequestId:guid}/approval")]
    public async Task<ActionResult<ApprovalResponse>> Get(Guid changeRequestId)
    {
        var approval = await db.Approvals.AsNoTracking().Include(a => a.Decisions)
            .SingleOrDefaultAsync(a => a.ChangeRequestId == changeRequestId);
        return approval is null ? NotFound() : ToResponse(approval);
    }

    /// <summary>Lets a build pipeline ask whether it may release a change: only when the answer is "Approved".</summary>
    [Authorize(Policy = ClientPermissions.ReadApprovals)]
    [HttpGet("change-requests/{changeRequestId:guid}/approval/status")]
    public async Task<ActionResult<ApprovalStatusResponse>> GetStatus(
        Guid changeRequestId, CancellationToken cancellationToken)
    {
        var clientToken = (await HttpContext.GetTokenAsync(ClientPermissions.Scheme, "access_token"))!;
        try
        {
            // An approved request can still be cancelled, and its approval does not change then.
            var changeRequest = await changeRequests.FindStatusAsync(changeRequestId, clientToken, cancellationToken);
            if (changeRequest is null)
            {
                return NotFound();
            }

            if (!changeRequest.IsSubmitted)
            {
                return new ApprovalStatusResponse("Cancelled");
            }
        }
        catch (ServiceUnavailableException ex)
        {
            logger.LogWarning(ex, "Could not check change request {ChangeRequestId}.", changeRequestId);
            return ServiceUnavailable();
        }

        var status = await db.Approvals
            .Where(a => a.ChangeRequestId == changeRequestId)
            .Select(a => (ApprovalStatus?)a.Status)
            .SingleOrDefaultAsync(cancellationToken);
        return new ApprovalStatusResponse(status?.ToString() ?? "NotStarted");
    }

    [HttpPost("change-requests/{changeRequestId:guid}/approval")]
    public async Task<IActionResult> Start(Guid changeRequestId, CancellationToken cancellationToken)
    {
        var accessToken = (await HttpContext.GetTokenAsync("access_token"))!;
        try
        {
            var changeRequest = await changeRequests.FindAsync(changeRequestId, accessToken, cancellationToken);
            if (changeRequest is null)
            {
                return NotFound();
            }

            if (changeRequest.OwnerId != UserId && !User.IsInRole(ApproverRole))
            {
                return Forbid();
            }

            if (!changeRequest.IsSubmitted)
            {
                return ConflictProblem("Only a submitted change request can be approved.");
            }

            if (await db.Approvals.AnyAsync(a => a.ChangeRequestId == changeRequestId, cancellationToken))
            {
                return AlreadyStarted();
            }

            if (await impacts.AnalyzeAsync(changeRequestId, accessToken, cancellationToken) is not var (risk, score, impact))
            {
                return NotFound();
            }

            var approval = new Approval(
                changeRequestId, changeRequest.Title, changeRequest.OwnerId, changeRequest.OwnerEmail,
                risk, score, impact, UserId, UserEmail);
            db.Approvals.Add(approval);
            db.AddEvent("approval.started", User.ToEventActor(), new ApprovalStarted(
                changeRequestId, approval.Title, approval.RequesterId, approval.Risk, approval.AffectedTeams));
            await db.SaveChangesAsync(cancellationToken);

            return CreatedAtAction(nameof(Get), new { changeRequestId }, ToResponse(approval));
        }
        catch (ServiceUnavailableException ex)
        {
            logger.LogWarning(ex, "Could not start the approval of change request {ChangeRequestId}.", changeRequestId);
            return ServiceUnavailable();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            return AlreadyStarted();
        }
    }

    [Authorize(Roles = ApproverRole)]
    [HttpPost("change-requests/{changeRequestId:guid}/approval/approve")]
    public Task<IActionResult> Approve(
        Guid changeRequestId, ApproveRequest? request, CancellationToken cancellationToken) =>
        Decide(changeRequestId, a => a.Approve(UserId, UserEmail, request?.Comment), cancellationToken);

    [Authorize(Roles = ApproverRole)]
    [HttpPost("change-requests/{changeRequestId:guid}/approval/reject")]
    public Task<IActionResult> Reject(
        Guid changeRequestId, RejectRequest request, CancellationToken cancellationToken) =>
        Decide(changeRequestId, a => a.Reject(UserId, UserEmail, request.Reason), cancellationToken);

    private async Task<IActionResult> Decide(
        Guid changeRequestId, Action<Approval> decide, CancellationToken cancellationToken)
    {
        var approval = await db.Approvals.Include(a => a.Decisions)
            .SingleOrDefaultAsync(a => a.ChangeRequestId == changeRequestId, cancellationToken);
        if (approval is null)
        {
            return NotFound();
        }

        if (approval.RequesterId == UserId)
        {
            return Forbid();
        }

        try
        {
            decide(approval);

            // The request may have been cancelled after the approval was started.
            var accessToken = (await HttpContext.GetTokenAsync("access_token"))!;
            var changeRequest = await changeRequests.FindAsync(changeRequestId, accessToken, cancellationToken);
            if (changeRequest is not { IsSubmitted: true })
            {
                return ConflictProblem("The change request is no longer submitted.");
            }

            var decision = approval.Decisions.Single(d => d.ApproverId == UserId);
            db.AddEvent("approval.decided", User.ToEventActor(), new ApprovalDecided(
                changeRequestId, approval.Title, decision.Outcome, decision.Comment));
            if (approval.Status != ApprovalStatus.Pending)
            {
                db.AddEvent("approval.completed", User.ToEventActor(), new ApprovalCompleted(
                    changeRequestId, approval.Title, approval.RequesterId, approval.Status, approval.AffectedTeams));
            }

            await db.SaveChangesAsync(cancellationToken);
            return Ok(ToResponse(approval));
        }
        catch (InvalidStateException ex)
        {
            return ConflictProblem(ex.Message);
        }
        catch (ServiceUnavailableException ex)
        {
            logger.LogWarning(ex, "Could not check change request {ChangeRequestId}.", changeRequestId);
            return ServiceUnavailable();
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            return ConflictProblem("Someone else decided at the same time. Reload the approval and try again.");
        }
    }

    private ObjectResult ServiceUnavailable() => Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        detail: "Another service did not answer. Nothing was saved; try again later.");

    private ObjectResult AlreadyStarted() =>
        ConflictProblem("The approval of this change request has already been started.");

    private ObjectResult ConflictProblem(string detail) =>
        Problem(statusCode: StatusCodes.Status409Conflict, detail: detail);

    private static ApprovalResponse ToResponse(Approval a) => new(
        a.ChangeRequestId, a.Title, a.RequesterId, a.RequesterEmail, a.Risk, a.Score, a.RequiredApprovals, a.ApprovalCount,
        a.Status, a.StartedById, a.StartedByEmail, a.StartedAt, a.CompletedAt,
        [.. a.Decisions
            .OrderBy(d => d.DecidedAt)
            .Select(d => new DecisionResponse(d.ApproverId, d.ApproverEmail, d.Outcome, d.Comment, d.DecidedAt))],
        a.Impact.AffectedAssetCount, a.Impact.AffectedTeamCount, a.Impact.AffectedAssets, a.Impact.MissingAssets,
        a.Impact.MissingColumns, a.Impact.Reasons);
}
