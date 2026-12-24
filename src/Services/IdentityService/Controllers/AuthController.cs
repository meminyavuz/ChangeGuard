using System.ComponentModel.DataAnnotations;
using ChangeGuard.IdentityService.Infrastructure.Identity;
using System.Security.Claims;
using ChangeGuard.IdentityService.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace ChangeGuard.IdentityService.Controllers;

public record LoginRequest([Required] string Email, [Required] string Password);

[ApiController]
[Route("api/auth")]
public class AuthController(
    UserManager<ApplicationUser> userManager,
    IPasswordHasher<ApplicationUser> passwordHasher,
    JwtTokenService tokens) : ControllerBase
{
    private static readonly string UnusedHash =
        new PasswordHasher<ApplicationUser>().HashPassword(new ApplicationUser(), Guid.NewGuid().ToString());

    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null || await userManager.IsLockedOutAsync(user))
        {
            // Hashing is slow. Without it, a fast answer would show that there is no such account.
            passwordHasher.VerifyHashedPassword(new ApplicationUser(), UnusedHash, request.Password);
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
}
