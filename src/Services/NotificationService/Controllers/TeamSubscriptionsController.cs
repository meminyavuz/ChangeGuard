using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ChangeGuard.NotificationService.Domain;
using ChangeGuard.NotificationService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.NotificationService.Controllers;

public record FollowTeamRequest([Required, StringLength(TeamSubscription.TeamMaxLength)] string Team);

public record TeamSubscriptionResponse(Guid Id, string Team);

[ApiController]
[Route("api/team-subscriptions")]
public class TeamSubscriptionsController(NotificationDbContext db) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue("sub")!);

    [HttpGet]
    public async Task<IReadOnlyList<TeamSubscriptionResponse>> List() =>
        await db.TeamSubscriptions
            .Where(s => s.UserId == UserId)
            .OrderBy(s => s.NormalizedTeam)
            .Select(s => new TeamSubscriptionResponse(s.Id, s.Team))
            .ToListAsync();

    [HttpPost]
    public async Task<IActionResult> Follow(FollowTeamRequest request)
    {
        var subscription = new TeamSubscription(UserId, request.Team);
        db.TeamSubscriptions.Add(subscription);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, detail: "You already follow this team.");
        }

        return CreatedAtAction(nameof(List), new TeamSubscriptionResponse(subscription.Id, subscription.Team));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Unfollow(Guid id)
    {
        var deleted = await db.TeamSubscriptions.Where(s => s.Id == id && s.UserId == UserId).ExecuteDeleteAsync();
        return deleted == 0 ? NotFound() : NoContent();
    }
}
