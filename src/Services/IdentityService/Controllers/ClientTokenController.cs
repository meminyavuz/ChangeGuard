using System.ComponentModel.DataAnnotations;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using ChangeGuard.IdentityService.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.IdentityService.Controllers;

public record ClientTokenRequest([Required] Guid? ClientId, [Required, StringLength(100)] string ClientSecret);

[ApiController]
[Route("api/auth/token")]
public class ClientTokenController(IdentityDbContext db, JwtTokenService tokens) : ControllerBase
{
    /// <summary>The login of a program. The secret is too long to guess, so there is no lockout.</summary>
    [HttpPost]
    public async Task<IActionResult> Create(ClientTokenRequest request)
    {
        var client = await db.ApiClients.AsNoTracking().SingleOrDefaultAsync(c => c.Id == request.ClientId);
        if (client is null || !client.HasSecret(request.ClientSecret))
        {
            return Unauthorized();
        }

        return Ok(new
        {
            AccessToken = tokens.CreateToken(client),
            ExpiresIn = (int)JwtTokenService.Lifetime.TotalSeconds
        });
    }
}
