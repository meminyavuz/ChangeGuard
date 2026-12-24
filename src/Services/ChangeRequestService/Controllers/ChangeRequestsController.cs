using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Security.Claims;
using ChangeGuard.ChangeRequestService.Domain;
using ChangeGuard.ChangeRequestService.Infrastructure.Catalog;
using ChangeGuard.ChangeRequestService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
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
    IReadOnlyList<ChangeRequestAssetResponse> Assets)
{
    public static readonly Expression<Func<ChangeRequest, ChangeRequestResponse>> FromEntity = r =>
        new ChangeRequestResponse(
            r.Id, r.Title, r.Reason, r.OwnerId, r.OwnerEmail, r.Status, r.CreatedAt, r.UpdatedAt,
            r.Assets
                .OrderBy(a => a.Name)
                .ThenBy(a => a.AssetId)
                .Select(a => new ChangeRequestAssetResponse(a.AssetId, a.Name, a.Type))
                .ToList());
}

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

    // Drafts belong to their owner; for anyone else they do not exist.
    private IQueryable<ChangeRequest> Visible => db.ChangeRequests.Where(r => r.OwnerId == UserId);

    [HttpGet]
    public async Task<ActionResult<ChangeRequestPageResponse>> List(
        [Range(1, 1_000_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20)
    {
        var totalCount = await Visible.CountAsync();
        var items = await Visible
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
    public async Task<IActionResult> Update(Guid id, SaveChangeRequestRequest request)
    {
        var changeRequest = await Visible.SingleOrDefaultAsync(r => r.Id == id);
        if (changeRequest is null)
        {
            return NotFound();
        }

        changeRequest.Update(request.Title, request.Reason);
        await db.SaveChangesAsync();

        return NoContent();
    }

    [HttpPut("{id:guid}/assets/{assetId:guid}")]
    public async Task<IActionResult> AddAsset(Guid id, Guid assetId, CancellationToken cancellationToken)
    {
        var changeRequest = await FindWithAssets(id);
        if (changeRequest is null)
        {
            return NotFound();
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
        catch (CatalogUnavailableException ex)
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
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            // A simultaneous request added the same asset first; the result is the same.
        }

        return NoContent();
    }

    [HttpDelete("{id:guid}/assets/{assetId:guid}")]
    public async Task<IActionResult> RemoveAsset(Guid id, Guid assetId)
    {
        var changeRequest = await FindWithAssets(id);
        if (changeRequest is null)
        {
            return NotFound();
        }

        changeRequest.RemoveAsset(assetId);
        await db.SaveChangesAsync();

        return NoContent();
    }

    private Task<ChangeRequest?> FindWithAssets(Guid id) =>
        Visible.Include(r => r.Assets).SingleOrDefaultAsync(r => r.Id == id);
}
