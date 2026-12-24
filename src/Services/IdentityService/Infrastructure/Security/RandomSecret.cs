using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace ChangeGuard.IdentityService.Infrastructure.Security;

/// <summary>
/// A secret that is too long to guess: a code sent by email or the secret of an API client. Only the hash is
/// stored, so secrets cannot be read from the database. Passwords need a slow hash instead, because people choose them.
/// </summary>
public static class RandomSecret
{
    public static string Create() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret));
}
