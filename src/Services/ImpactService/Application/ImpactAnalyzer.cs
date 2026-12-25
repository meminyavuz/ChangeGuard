using ChangeGuard.ImpactService.Domain;
using ChangeGuard.ImpactService.Infrastructure.Services;
using ChangeGuard.ServiceClients;

namespace ChangeGuard.ImpactService.Application;

/// <param name="Uses">The changed and affected assets that it uses directly: the reason why it is affected.</param>
public record AffectedAsset(
    Guid Id, string Name, string Type, string OwnerTeam, int Level, IReadOnlyList<Guid> Uses);

public record Impact(
    RiskLevel Risk,
    int AffectedAssetCount,
    int AffectedTeamCount,
    IReadOnlyList<AffectedAsset> AffectedAssets,
    IReadOnlyList<ChangeRequestAsset> MissingAssets);

public class ImpactAnalyzer(ChangeRequestClient changeRequests, CatalogClient catalog, IConfiguration configuration)
{
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(configuration.GetValue("Analysis:TimeoutSeconds", 15));

    /// <summary>Returns null when the change request does not exist or the user cannot see it.</summary>
    /// <exception cref="ServiceUnavailableException">A complete result could not be produced.</exception>
    public Task<Impact?> AnalyzeRequestAsync(
        Guid changeRequestId, string accessToken, CancellationToken cancellationToken) =>
        LimitTimeAsync(async token =>
        {
            var changeRequest = await changeRequests.FindAsync(changeRequestId, accessToken, token);
            if (changeRequest is null)
            {
                return null;
            }

            var (affected, missingIds) = await FindAffectedAsync(
                [.. changeRequest.Assets.Select(a => a.Id)], accessToken, token);
            return ToImpact(affected, [.. changeRequest.Assets.Where(a => missingIds.Contains(a.Id))]);
        }, cancellationToken);

    /// <summary>Shows what a change of one asset would affect. Returns null when the asset does not exist.</summary>
    /// <exception cref="ServiceUnavailableException">A complete result could not be produced.</exception>
    public Task<Impact?> AnalyzeAssetAsync(Guid assetId, string accessToken, CancellationToken cancellationToken) =>
        LimitTimeAsync(async token =>
        {
            var (affected, missingIds) = await FindAffectedAsync([assetId], accessToken, token);
            return missingIds.Contains(assetId) ? null : ToImpact(affected, []);
        }, cancellationToken);

    private async Task<Impact?> LimitTimeAsync(
        Func<CancellationToken, Task<Impact?>> analyze, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);

        try
        {
            return await analyze(timeout.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ServiceUnavailableException("The analysis took too long.", ex);
        }
    }

    private async Task<(List<AffectedAsset> Affected, HashSet<Guid> MissingIds)> FindAffectedAsync(
        HashSet<Guid> selectedIds, string accessToken, CancellationToken cancellationToken)
    {
        var missingIds = new HashSet<Guid>();
        var affected = new List<AffectedAsset>();
        var uses = new Dictionary<Guid, List<Guid>>();

        // Breadth first: each asset is visited once, at its nearest level, so cycles end.
        var visited = new HashSet<Guid>(selectedIds);
        IReadOnlyList<Guid> current = [.. selectedIds];
        for (var level = 1; current.Count > 0; level++)
        {
            var next = new List<Guid>();
            foreach (var assetIds in current.Chunk(CatalogClient.MaxAssetsPerSearch))
            {
                var result = await catalog.SearchDependentsAsync(assetIds, accessToken, cancellationToken);
                missingIds.UnionWith(result.MissingAssetIds);
                foreach (var usage in result.Usages)
                {
                    if (!uses.TryGetValue(usage.AssetId, out var used))
                    {
                        uses[usage.AssetId] = used = [];
                    }

                    used.Add(usage.DependsOnId);
                }

                foreach (var asset in result.Dependents.Where(a => visited.Add(a.Id)))
                {
                    affected.Add(new AffectedAsset(asset.Id, asset.Name, asset.Type, asset.OwnerTeam, level, uses[asset.Id]));
                    next.Add(asset.Id);
                }
            }

            current = next;
        }

        return (affected, missingIds);
    }

    private static Impact ToImpact(List<AffectedAsset> affected, List<ChangeRequestAsset> missing)
    {
        var teamCount = affected.Select(a => a.OwnerTeam).Distinct(StringComparer.OrdinalIgnoreCase).Count();

        return new Impact(
            Risk.Evaluate(affected.Count, teamCount, missing.Count > 0),
            affected.Count,
            teamCount,
            [.. affected.OrderBy(a => a.Level).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Id)],
            missing);
    }
}
