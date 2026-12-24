using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace ChangeGuard.IdentityService.Infrastructure.Security;

/// <summary>
/// A secret that is sent by email and proves that someone can read the mailbox. Only the hash is stored,
/// so the codes cannot be read from the database.
/// </summary>
public static class EmailCode
{
    public static string Create() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string code) => SHA256.HashData(Encoding.UTF8.GetBytes(code));
}
