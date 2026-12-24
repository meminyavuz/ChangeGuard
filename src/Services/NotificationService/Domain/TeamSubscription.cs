namespace ChangeGuard.NotificationService.Domain;

/// <summary>A user who wants to hear about changes that affect a team.</summary>
public class TeamSubscription
{
    public const int TeamMaxLength = 100;

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string Team { get; private set; } = string.Empty;
    public string NormalizedTeam { get; private set; } = string.Empty;

    private TeamSubscription()
    {
    }

    public TeamSubscription(Guid userId, string team)
    {
        Id = Guid.CreateVersion7();
        UserId = userId;
        Team = team.Trim();
        NormalizedTeam = Normalize(team);
    }

    /// <summary>Team names are plain text in the Catalog, so they are compared without case.</summary>
    public static string Normalize(string team) => team.Trim().ToUpperInvariant();
}
