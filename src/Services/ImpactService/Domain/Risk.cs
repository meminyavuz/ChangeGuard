namespace ChangeGuard.ImpactService.Domain;

public enum RiskLevel
{
    Low,
    Medium,
    High,
    Unknown
}

public enum RiskReasonKind
{
    AffectedTeams,
    AffectedAssets,
    /// <summary>At least one asset changes as a whole.</summary>
    WholeAsset,
    /// <summary>A column is deleted or renamed.</summary>
    ColumnRemoved,
    ColumnTypeChanged,
    /// <summary>Nobody knows all the columns that some affected assets use.</summary>
    UnknownColumns
}

/// <param name="Count">How many teams or assets it is about. Null when it is about the change itself.</param>
public record RiskReason(RiskReasonKind Kind, int? Count, int Points);

/// <summary>
/// The score is a sum of simple rules and not a probability. More than one team or more than five assets
/// always make the risk high, whatever the change is.
/// </summary>
/// <param name="Score">Between 0 and 100. Null when something is missing, because then it would look too exact.</param>
/// <param name="Reasons">They add up to the score, the largest first.</param>
public record Risk(RiskLevel Level, int? Score, IReadOnlyList<RiskReason> Reasons)
{
    private const int HighFrom = 50;

    /// <param name="change">The most dangerous change of the request.</param>
    public static Risk Evaluate(
        int affectedAssets, int affectedTeams, int uncertainAssets, RiskReasonKind change, bool hasMissingParts)
    {
        List<RiskReason> reasons = [];
        if (affectedAssets > 0)
        {
            reasons.Add(new(RiskReasonKind.AffectedTeams, affectedTeams, affectedTeams switch { 1 => 10, 2 => 30, _ => 40 }));
            reasons.Add(new(RiskReasonKind.AffectedAssets, affectedAssets, Math.Min(affectedAssets * 5, 30)));
            reasons.Add(new(change, null, change == RiskReasonKind.ColumnTypeChanged ? 10 : 20));
            if (uncertainAssets > 0)
            {
                reasons.Add(new(RiskReasonKind.UnknownColumns, uncertainAssets, 10));
            }
        }

        var score = reasons.Sum(r => r.Points);
        var level = score >= HighFrom ? RiskLevel.High : score > 0 ? RiskLevel.Medium : RiskLevel.Low;

        // Nobody can tell who used an asset or a column that is no longer in the catalog.
        return hasMissingParts
            ? new Risk(level == RiskLevel.High ? level : RiskLevel.Unknown, null, [])
            : new Risk(level, score, [.. reasons.OrderByDescending(r => r.Points)]);
    }
}
