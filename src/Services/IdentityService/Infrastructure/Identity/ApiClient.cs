using System.Security.Cryptography;
using ChangeGuard.IdentityService.Infrastructure.Security;

namespace ChangeGuard.IdentityService.Infrastructure.Identity;

/// <summary>The account of a program, such as a build pipeline.</summary>
public class ApiClient
{
    public const int NameMaxLength = 100;

    public Guid Id { get; private set; }
    public string Name { get; private set; } = string.Empty;

    /// <summary>Fixed, so that an existing secret never gets more power.</summary>
    public string[] Permissions { get; private set; } = [];

    public byte[] SecretHash { get; private set; } = [];
    public DateTimeOffset CreatedAt { get; private set; }

    private ApiClient()
    {
    }

    public ApiClient(string name, IEnumerable<string> permissions)
    {
        Id = Guid.CreateVersion7();
        Name = name;
        Permissions = [.. permissions.Distinct()];
        CreatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>Returns the new secret, which cannot be read again. The old one stops working.</summary>
    public string RenewSecret()
    {
        var secret = RandomSecret.Create();
        SecretHash = RandomSecret.Hash(secret);
        return secret;
    }

    public bool HasSecret(string secret) =>
        CryptographicOperations.FixedTimeEquals(SecretHash, RandomSecret.Hash(secret));
}

/// <summary>Published as "client.created", "client.secret-renewed" and "client.deleted".</summary>
public record ApiClientEvent(Guid ClientId, string ClientName, IReadOnlyList<string> Permissions);
