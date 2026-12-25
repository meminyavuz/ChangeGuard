namespace ChangeGuard.IdentityService.Infrastructure.Identity;

/// <summary>What an admin can allow a program to do. The other services check it, under the same names.</summary>
public static class ClientPermissionNames
{
    public static readonly string[] All = ["approvals:read", "catalog:sync", "impact:read"];
}
