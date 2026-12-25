using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Security.Claims;
using ChangeGuard.Authentication;
using ChangeGuard.ChangeRequestService.Domain;
using ChangeGuard.ChangeRequestService.Infrastructure.Catalog;
using ChangeGuard.ChangeRequestService.Infrastructure.Persistence;
using ChangeGuard.Messaging;
using ChangeGuard.ServiceClients;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.ChangeRequestService.Controllers;

public record SaveChangeRequestRequest(
    [Required, StringLength(ChangeRequest.TitleMaxLength)] string Title,
    [Required, StringLength(ChangeRequest.ReasonMaxLength)] string Reason);

public record ChangeRequestAssetResponse(Guid Id, string Name, string Type);

public record ChangeRequestResponse(
    Guid Id,
    string Title,
    string Reason,
    Guid OwnerId,
    string OwnerEmail,
    ChangeRequestStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? CancelledAt,
    IReadOnlyList<ChangeRequestAssetResponse> Assets)
{
    public static readonly Expression<Func<ChangeRequest, ChangeRequestResponse>> FromEntity = r =>
        new ChangeRequestResponse(
            r.Id, r.Title, r.Reason, r.OwnerId, r.OwnerEmail, r.Status, r.CreatedAt, r.UpdatedAt,
            r.SubmittedAt, r.CancelledAt,
            r.Assets
                .OrderBy(a => a.Name)
                .ThenBy(a => a.AssetId)
                .Select(a => new ChangeRequestAssetResponse(a.AssetId, a.Name, a.Type))
                .ToList());
}

public record ChangeRequestStatusResponse(ChangeRequestStatus Status);

public record ChangeRequestPageResponse(
    IReadOnlyList<ChangeRequestResponse> Items, int Page, int PageSize, int TotalCount);

[ApiController]
[Route("api/change-requests")]
public class ChangeRequestsController(
    ChangeRequestDbContext db,
    CatalogClient catalog,
    ILogger<ChangeRequestsController> logger) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue("sub")!);

    // For anyone but its owner, a request does not exist until it is submitted.
    private IQueryable<ChangeRequest> Visible =>
        db.ChangeRequests.Where(r => r.OwnerId == UserId || r.SubmittedAt != null);

    /// <param name="search">Only requests with this text in their title.</param>
    /// <param name="status">Only requests with this status.</param>
    /// <param name="id">Only these requests.</param>
    /// <param name="mine">Only requests of the caller.</param>
    [HttpGet]
    public async Task<ActionResult<ChangeRequestPageResponse>> List(
        [StringLength(ChangeRequest.TitleMaxLength)] string? search,
        ChangeRequestStatus? status,
        [FromQuery, MaxLength(100)] Guid[]? id,
        bool mine = false,
        [Range(1, 1_000_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20)
    {
        var query = Visible.Where(r => (status == null || r.Status == status) && (!mine || r.OwnerId == UserId));
        if (id is { Length: > 0 })
        {
            query = query.Where(r => id.Contains(r.Id));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            // The user searches for text, so characters with a meaning in SQL patterns lose it.
            var part = search.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
            query = query.Where(r => EF.Functions.ILike(r.Title, $"%{part}%", @"\"));
        }

        var totalCount = await query.CountAsync();
        var items = await query
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(ChangeRequestResponse.FromEntity)
            .ToListAsync();

        return new ChangeRequestPageResponse(items, page, pageSize, totalCount);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ChangeRequestResponse>> Get(Guid id)
    {
        var response = await Visible
            .Where(r => r.Id == id)
            .Select(ChangeRequestResponse.FromEntity)
            .SingleOrDefaultAsync();

        return response is null ? NotFound() : response;
    }

    /// <summary>For the Approval Service, when a program asks it for a status. It contains no personal data.</summary>
    [Authorize(Policy = ClientPermissions.ReadApprovals)]
    [HttpGet("{id:guid}/status")]
    public async Task<ActionResult<ChangeRequestStatusResponse>> GetStatus(Guid id)
    {
        var response = await db.ChangeRequests
            .Where(r => r.Id == id && r.SubmittedAt != null)
            .Select(r => new ChangeRequestStatusResponse(r.Status))
            .SingleOrDefaultAsync();

        return response is null ? NotFound() : response;
    }

    [HttpPost]
    public async Task<IActionResult> Create(SaveChangeRequestRequest request)
    {
        var changeRequest = new ChangeRequest(
            request.Title, request.Reason, UserId, User.FindFirstValue("email")!);
        db.ChangeRequests.Add(changeRequest);
        await db.SaveChangesAsync();

        var response = await db.ChangeRequests
            .Where(r => r.Id == changeRequest.Id)
            .Select(ChangeRequestResponse.FromEntity)
            .SingleAsync();
        return CreatedAtAction(nameof(Get), new { id = changeRequest.Id }, response);
    }

    [HttpPut("{id:guid}")]
    public Task<IActionResult> Update(Guid id, SaveChangeRequestRequest request) =>
        Change(id, changeRequest => changeRequest.Update(request.Title, request.Reason));

    [HttpPost("{id:guid}/submit")]
    public Task<IActionResult> Submit(Guid id) => Change(id, changeRequest =>
    {
        changeRequest.Submit();
        AddEvent("change-request.submitted", changeRequest);
    });

    [HttpPost("{id:guid}/cancel")]
    public Task<IActionResult> Cancel(Guid id) => Change(id, changeRequest =>
    {
        changeRequest.Cancel();
        // A request that was never submitted is private to its owner, also in events.
        if (changeRequest.SubmittedAt is not null)
        {
            AddEvent("change-request.cancelled", changeRequest);
        }
    });

    [HttpDelete("{id:guid}/assets/{assetId:guid}")]
    public Task<IActionResult> RemoveAsset(Guid id, Guid assetId) =>
        Change(id, changeRequest => changeRequest.RemoveAsset(assetId));

    [HttpPut("{id:guid}/assets/{assetId:guid}")]
    public async Task<IActionResult> AddAsset(Guid id, Guid assetId, CancellationToken cancellationToken)
    {
        var (changeRequest, error) = await FindOwn(id);
        if (changeRequest is null)
        {
            return error!;
        }

        if (changeRequest.Status != ChangeRequestStatus.Draft)
        {
            return ConflictProblem("Only a draft can be changed or submitted.");
        }

        if (changeRequest.HasAsset(assetId))
        {
            return NoContent();
        }

        CatalogAsset? asset;
        try
        {
            var accessToken = await HttpContext.GetTokenAsync("access_token");
            asset = await catalog.FindAssetAsync(assetId, accessToken!, cancellationToken);
        }
        catch (ServiceUnavailableException ex)
        {
            logger.LogWarning(ex, "Could not look up asset {AssetId} in the Catalog Service.", assetId);
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                detail: "The Catalog Service is not available. Try again later.");
        }

        if (asset is null)
        {
            return NotFound();
        }

        changeRequest.AddAsset(assetId, asset.Name, asset.Type);
        if (await TrySaveAsync())
        {
            return NoContent();
        }

        // A simultaneous request may have added the same asset first; then the result is what was asked for.
        var alreadyAdded = await db.ChangeRequests.AsNoTracking().AnyAsync(r =>
            r.Id == id && r.Status == ChangeRequestStatus.Draft && r.Assets.Any(a => a.AssetId == assetId));
        return alreadyAdded ? NoContent() : ChangedMeanwhile();
    }

    private void AddEvent(string type, ChangeRequest changeRequest) =>
        db.AddEvent(type, User.ToEventActor(), new ChangeRequestEvent(
            changeRequest.Id, changeRequest.Title,
            [.. changeRequest.Assets.Select(a => new EventAsset(a.AssetId, a.Name, a.Type))]));

    private async Task<IActionResult> Change(Guid id, Action<ChangeRequest> change)
    {
        var (changeRequest, error) = await FindOwn(id);
        if (changeRequest is null)
        {
            return error!;
        }

        try
        {
            change(changeRequest);
        }
        catch (InvalidStateException ex)
        {
            return ConflictProblem(ex.Message);
        }

        return await TrySaveAsync() ? NoContent() : ChangedMeanwhile();
    }

    private async Task<(ChangeRequest? ChangeRequest, IActionResult? Error)> FindOwn(Guid id)
    {
        var changeRequest = await Visible.Include(r => r.Assets).SingleOrDefaultAsync(r => r.Id == id);
        if (changeRequest is null)
        {
            return (null, NotFound());
        }

        return changeRequest.OwnerId == UserId ? (changeRequest, null) : (null, Forbid());
    }

    /// <summary>Returns false when another request changed the same data first.</summary>
    private async Task<bool> TrySaveAsync()
    {
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            return false;
        }
    }

    private ObjectResult ChangedMeanwhile() =>
        ConflictProblem("The change request was changed by another request. Reload it and try again.");

    private ObjectResult ConflictProblem(string detail) =>
        Problem(statusCode: StatusCodes.Status409Conflict, detail: detail);
}
