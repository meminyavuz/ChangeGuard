using System.Security.Claims;
using ChangeGuard.IdentityService.Infrastructure.Identity;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ChangeGuard.IdentityService.Infrastructure.Security;

public class JwtTokenService(RsaSecurityKey signingKey)
{
    public const string Issuer = "changeguard-identity";
    public const string Audience = "changeguard";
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
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email!),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                .. roles.Select(role => new Claim(RoleClaimType, role))
            ]),
            Expires = DateTime.UtcNow.Add(Lifetime),
            SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256)
        });
}
