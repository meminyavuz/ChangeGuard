namespace ChangeGuard.IdentityService.Infrastructure.Identity;

/// <summary>Someone forgot the password of an address. It is changed when the code from the email comes back.</summary>
public class PasswordResetRequest
{
    public Guid Id { get; private set; }
    public string NormalizedEmail { get; private set; } = string.Empty;

    /// <summary>Null when the address has no account, so there is nothing to reset.</summary>
    public byte[]? CodeHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    private PasswordResetRequest()
    {
    }

    public PasswordResetRequest(string normalizedEmail, byte[]? codeHash)
    {
        Id = Guid.CreateVersion7();
        NormalizedEmail = normalizedEmail;
        CodeHash = codeHash;
        CreatedAt = DateTimeOffset.UtcNow;
    }
}

/// <summary>Published as "password.reset".</summary>
public record PasswordResetEvent(Guid UserId, string UserEmail);
