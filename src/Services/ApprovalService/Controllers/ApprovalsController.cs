using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ChangeGuard.ApprovalService.Domain;
using ChangeGuard.ApprovalService.Infrastructure.Persistence;
using ChangeGuard.ApprovalService.Infrastructure.Services;
using ChangeGuard.ServiceClients;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.ApprovalService.Controllers;

public record ApprovalResponse(
    Guid ChangeRequestId,
    string Title,
    Guid RequesterId,
    string RequesterEmail,
    RiskLevel Risk,
    int RequiredApprovals,
    ApprovalStatus Status,
    Guid StartedById,
    string StartedByEmail,
    DateTimeOffset StartedAt,
    int AffectedAssetCount,
    int AffectedTeamCount,
    IReadOnlyList<AffectedAsset> AffectedAssets,
    IReadOnlyList<MissingAsset> MissingAssets);

public record ApprovalSummaryResponse(
    Guid ChangeRequestId,
    string Title,
    string RequesterEmail,
    RiskLevel Risk,
    int RequiredApprovals,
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

    [HttpGet("approvals")]
    public async Task<ActionResult<ApprovalPageResponse>> List(
        ApprovalStatus? status,
        [Range(1, 1_000_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20)
    {
        var query = db.Approvals.Where(a => status == null || a.Status == status);

        var totalCount = await query.CountAsync();
        var items = await query
            .OrderByDescending(a => a.StartedAt)
            .ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new ApprovalSummaryResponse(
                a.ChangeRequestId, a.Title, a.RequesterEmail, a.Risk, a.RequiredApprovals, a.Status, a.StartedAt))
            .ToListAsync();

        return new ApprovalPageResponse(items, page, pageSize, totalCount);
    }

    [HttpGet("change-requests/{changeRequestId:guid}/approval")]
    public async Task<ActionResult<ApprovalResponse>> Get(Guid changeRequestId)
    {
        var approval = await db.Approvals.AsNoTracking()
            .SingleOrDefaultAsync(a => a.ChangeRequestId == changeRequestId);
        return approval is null ? NotFound() : ToResponse(approval);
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

            if (await impacts.AnalyzeAsync(changeRequestId, accessToken, cancellationToken) is not var (risk, impact))
            {
                return NotFound();
            }

            var approval = new Approval(
                changeRequestId, changeRequest.Title, changeRequest.OwnerId, changeRequest.OwnerEmail,
                risk, impact, UserId, UserEmail);
            db.Approvals.Add(approval);
            await db.SaveChangesAsync(cancellationToken);

            return CreatedAtAction(nameof(Get), new { changeRequestId }, ToResponse(approval));
        }
        catch (ServiceUnavailableException ex)
        {
            logger.LogWarning(ex, "Could not start the approval of change request {ChangeRequestId}.", changeRequestId);
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                detail: "Another service did not answer. Nothing was saved; try again later.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            return AlreadyStarted();
        }
    }

    private ObjectResult AlreadyStarted() =>
        ConflictProblem("The approval of this change request has already been started.");

    private ObjectResult ConflictProblem(string detail) =>
        Problem(statusCode: StatusCodes.Status409Conflict, detail: detail);

    private static ApprovalResponse ToResponse(Approval a) => new(
        a.ChangeRequestId, a.Title, a.RequesterId, a.RequesterEmail, a.Risk, a.RequiredApprovals, a.Status,
        a.StartedById, a.StartedByEmail, a.StartedAt,
        a.Impact.AffectedAssetCount, a.Impact.AffectedTeamCount, a.Impact.AffectedAssets, a.Impact.MissingAssets);
}
