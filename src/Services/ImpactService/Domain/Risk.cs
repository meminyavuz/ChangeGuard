namespace ChangeGuard.ImpactService.Domain;

public enum RiskLevel
{
    Low,
    Medium,
    High,
    Unknown
}

public static class Risk
{
    private const int MediumMaxAssets = 5;

    public static RiskLevel Evaluate(int affectedAssets, int affectedTeams, bool hasMissingParts)
    {
        if (affectedAssets > MediumMaxAssets || affectedTeams > 1)
        {
            return RiskLevel.High;
        }

        // Nobody can tell who used an asset or a column that is no longer in the catalog.
        if (hasMissingParts)
        {
            return RiskLevel.Unknown;
        }

        return affectedAssets == 0 ? RiskLevel.Low : RiskLevel.Medium;
    }
}
