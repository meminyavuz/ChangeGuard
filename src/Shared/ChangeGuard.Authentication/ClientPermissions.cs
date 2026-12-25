namespace ChangeGuard.Authentication;

/// <summary>
/// What a program, such as a build pipeline, may do. Each permission is also the name of a policy,
/// which accepts only programs with that permission and no users.
/// </summary>
public static class ClientPermissions
{
    /// <summary>The authentication scheme of programs.</summary>
    public const string Scheme = "Client";

    public const string ReadApprovals = "approvals:read";
    public const string SyncCatalog = "catalog:sync";
    public const string ReadImpact = "impact:read";

    /// <summary>
    /// A policy for what the Impact Service asks with the token of its caller: every user, and programs
    /// with <see cref="ReadImpact"/>.
    /// </summary>
    public const string UserOrReadImpact = "user or impact:read";

    internal static readonly string[] All = [ReadApprovals, SyncCatalog, ReadImpact];
}
