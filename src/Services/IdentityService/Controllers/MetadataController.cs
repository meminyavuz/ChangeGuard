using ChangeGuard.IdentityService.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace ChangeGuard.IdentityService.Controllers;

[ApiController]
[Route(".well-known")]
public class MetadataController(JwtTokenService tokens) : ControllerBase
{
    [HttpGet("openid-configuration")]
    public IActionResult Configuration() => Ok(new
    {
        issuer = JwtTokenService.Issuer,
        jwks_uri = $"{Request.Scheme}://{Request.Host}/.well-known/jwks.json"
    });

    [HttpGet("jwks.json")]
    public IActionResult Keys() => Ok(new { keys = new[] { tokens.GetPublicKey() } });
}
