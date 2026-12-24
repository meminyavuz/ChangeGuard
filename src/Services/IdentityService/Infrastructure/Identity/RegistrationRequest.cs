namespace ChangeGuard.IdentityService.Infrastructure.Identity;

/// <summary>Someone asked to register an address. The account is created when the code from the email comes back.</summary>
public class RegistrationRequest
{
    public Guid Id { get; private set; }
    public string Email { get; private set; } = string.Empty;
    public string NormalizedEmail { get; private set; } = string.Empty;

    /// <summary>Null when the address already had an account, so there is nothing to confirm.</summary>
    public byte[]? CodeHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    private RegistrationRequest()
    {
    }

    public RegistrationRequest(string email, string normalizedEmail, byte[]? codeHash)
    {
        Id = Guid.CreateVersion7();
        Email = email;
        NormalizedEmail = normalizedEmail;
        CodeHash = codeHash;
        CreatedAt = DateTimeOffset.UtcNow;
    }
}
