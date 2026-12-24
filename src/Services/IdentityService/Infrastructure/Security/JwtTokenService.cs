using System.Security.Claims;
using ChangeGuard.IdentityService.Infrastructure.Identity;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ChangeGuard.IdentityService.Infrastructure.Security;

public class JwtTokenService(RsaSecurityKey signingKey)
{
    public const string Issuer = "changeguard-identity";
    public const string Audience = "changeguard";

    /// <summary>Separate, so that a program is rejected everywhere it is not expressly allowed.</summary>
    public const string ClientAudience = "changeguard-clients";

    public const string RoleClaimType = "role";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    public object GetPublicKey()
    {
        var parameters = signingKey.Rsa.ExportParameters(includePrivateParameters: false);
        return new
        {
            kty = "RSA",
            use = "sig",
            alg = SecurityAlgorithms.RsaSha256,
            kid = signingKey.KeyId,
            n = Base64UrlEncoder.Encode(parameters.Modulus),
            e = Base64UrlEncoder.Encode(parameters.Exponent)
        };
    }

    public string CreateToken(ApplicationUser user, IEnumerable<string> roles) =>
        CreateToken(
            Audience,
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email!),
                .. roles.Select(role => new Claim(RoleClaimType, role))
            ]);

    public string CreateToken(ApiClient client) =>
        CreateToken(
            ClientAudience,
            [
                new Claim(JwtRegisteredClaimNames.Sub, client.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Name, client.Name),
                .. client.Permissions.Select(permission => new Claim("permission", permission))
            ]);

    private string CreateToken(string audience, IEnumerable<Claim> claims) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Subject = new ClaimsIdentity([.. claims, new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())]),
            Expires = DateTime.UtcNow.Add(Lifetime),
            SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256)
        });
}
