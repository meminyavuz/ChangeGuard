namespace ChangeGuard.IdentityService.Infrastructure.Identity;

/// <summary>Published as "role.granted" and "role.revoked".</summary>
public record RoleEvent(Guid UserId, string UserEmail, string Role);
