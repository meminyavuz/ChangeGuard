using System.ComponentModel.DataAnnotations;
using ChangeGuard.IdentityService.Infrastructure.Identity;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using System.Security.Claims;
using ChangeGuard.IdentityService.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.IdentityService.Controllers;

public record RegisterRequest(
    [Required, EmailAddress, StringLength(256)] string Email,
    [Required] string Password);

public record LoginRequest([Required] string Email, [Required] string Password);

[ApiController]
[Route("api/auth")]
public class AuthController(UserManager<ApplicationUser> userManager, JwtTokenService tokens, IdentityDbContext db) : ControllerBase
{
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null || await userManager.IsLockedOutAsync(user))
        {
            return Unauthorized();
        }

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            await userManager.AccessFailedAsync(user);
            return Unauthorized();
        }

        await userManager.ResetAccessFailedCountAsync(user);

        return Ok(new
        {
            AccessToken = tokens.CreateToken(user, await userManager.GetRolesAsync(user)),
            ExpiresIn = (int)JwtTokenService.Lifetime.TotalSeconds
        });
    }

    [Authorize]
    [HttpGet("me")]
    public IActionResult Me() =>
        Ok(new { Id = User.FindFirstValue("sub"), Email = User.FindFirstValue("email") });

    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var user = new ApplicationUser { UserName = request.Email, Email = request.Email };

        await using var transaction = await db.Database.BeginTransactionAsync();

        IdentityResult result;
        try
        {
            result = await userManager.CreateAsync(user, request.Password);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            return Conflict();
        }

        if (result.Succeeded)
        {
            var roleResult = await userManager.AddToRoleAsync(user, RoleNames.User);
            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException($"Could not grant the default role: {roleResult}");
            }

            await transaction.CommitAsync();
            return StatusCode(StatusCodes.Status201Created, new { user.Id, user.Email });
        }

        if (result.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
        {
            return Conflict();
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Code, error.Description);
        }

        return ValidationProblem(ModelState);
    }
}

