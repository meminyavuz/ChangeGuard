using ChangeGuard.IdentityService.Infrastructure.Identity;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using ChangeGuard.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.IdentityService.Controllers;

[ApiController]
[Authorize(Roles = RoleNames.Admin)]
[Route("api/users/{userId:guid}/roles/{roleName}")]
public class UserRolesController(UserManager<ApplicationUser> userManager, IdentityDbContext db) : ControllerBase
{
    [HttpPut]
    public Task<IActionResult> Grant(Guid userId, string roleName) => ChangeRole(userId, roleName, grant: true);

    [HttpDelete]
    public Task<IActionResult> Revoke(Guid userId, string roleName) => ChangeRole(userId, roleName, grant: false);

    private async Task<IActionResult> ChangeRole(Guid userId, string roleName, bool grant)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();

        // Locking the role row makes concurrent changes to the same role wait for each other,
        // so two admins cannot remove one another and leave the system without an admin.
        var normalizedName = userManager.NormalizeName(roleName);
        var role = (await db.Roles
            .FromSql($"""SELECT * FROM "AspNetRoles" WHERE "NormalizedName" = {normalizedName} FOR UPDATE""")
            .ToListAsync())
            .SingleOrDefault();
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (role is null || user is null)
        {
            return NotFound();
        }

        if (await userManager.IsInRoleAsync(user, role.Name!) == grant)
        {
            return NoContent();
        }

        if (!grant && role.Name == RoleNames.Admin && await db.UserRoles.CountAsync(ur => ur.RoleId == role.Id) == 1)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, detail: "The last admin cannot be removed.");
        }

        var result = grant
            ? await userManager.AddToRoleAsync(user, role.Name!)
            : await userManager.RemoveFromRoleAsync(user, role.Name!);
        if (!result.Succeeded)
        {
            return Conflict();
        }

        db.AddEvent(
            grant ? "role.granted" : "role.revoked", User.ToEventActor(), new RoleEvent(user.Id, user.Email!, role.Name!));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return NoContent();
    }
}
