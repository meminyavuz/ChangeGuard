using System.ComponentModel.DataAnnotations;
using ChangeGuard.IdentityService.Infrastructure.Identity;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.IdentityService.Controllers;

public record UserResponse(Guid Id, string Email, IReadOnlyList<string> Roles);

public record UserPageResponse(IReadOnlyList<UserResponse> Items, int Page, int PageSize, int TotalCount);

[ApiController]
[Authorize(Roles = RoleNames.Admin)]
[Route("api/users")]
public class UsersController(IdentityDbContext db, ILookupNormalizer normalizer) : ControllerBase
{
    /// <param name="search">A part of the email.</param>
    [HttpGet]
    public async Task<ActionResult<UserPageResponse>> List(
        [StringLength(256)] string? search,
        [StringLength(256)] string? role,
        [Range(1, 1_000_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20)
    {
        var (normalizedSearch, normalizedRole) = (normalizer.NormalizeEmail(search), normalizer.NormalizeName(role));
        var query = db.Users.AsNoTracking().Where(u =>
            (normalizedSearch == null || u.NormalizedEmail!.Contains(normalizedSearch))
            && (normalizedRole == null || db.UserRoles.Any(ur =>
                ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.NormalizedName == normalizedRole))));

        var totalCount = await query.CountAsync();
        var items = await query
            .OrderBy(u => u.NormalizedEmail)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(u => new UserResponse(
                u.Id,
                u.Email!,
                db.UserRoles
                    .Where(ur => ur.UserId == u.Id)
                    .Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name!)
                    .OrderBy(name => name)
                    .ToList()))
            .ToListAsync();

        return new UserPageResponse(items, page, pageSize, totalCount);
    }
}
