using ChangeGuard.ImpactService.Domain;
using ChangeGuard.ImpactService.Infrastructure.Services;
using ChangeGuard.ServiceClients;

namespace ChangeGuard.ImpactService.Application;

public record AffectedAsset(Guid Id, string Name, string Type, string OwnerTeam, int Level);

public record Impact(
    Guid ChangeRequestId,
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
    public async Task<Impact?> AnalyzeAsync(Guid changeRequestId, string accessToken, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);

        try
        {
            var changeRequest = await changeRequests.FindAsync(changeRequestId, accessToken, timeout.Token);
            return changeRequest is null ? null : await AnalyzeAsync(changeRequest, accessToken, timeout.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ServiceUnavailableException("The analysis took too long.", ex);
        }
    }

    private async Task<Impact> AnalyzeAsync(
        ChangeRequest changeRequest, string accessToken, CancellationToken cancellationToken)
    {
        var selectedIds = changeRequest.Assets.Select(a => a.Id).ToHashSet();
        var missingIds = new HashSet<Guid>();
        var affected = new List<AffectedAsset>();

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
                foreach (var asset in result.Dependents.Where(a => visited.Add(a.Id)))
                {
                    affected.Add(new AffectedAsset(asset.Id, asset.Name, asset.Type, asset.OwnerTeam, level));
                    next.Add(asset.Id);
                }
            }

            current = next;
        }

        var missing = changeRequest.Assets.Where(a => missingIds.Contains(a.Id)).ToList();
        var teamCount = affected.Select(a => a.OwnerTeam).Distinct(StringComparer.OrdinalIgnoreCase).Count();

        return new Impact(
            changeRequest.Id,
            Risk.Evaluate(affected.Count, teamCount, missing.Count > 0),
            affected.Count,
            teamCount,
            [.. affected.OrderBy(a => a.Level).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Id)],
            missing);
    }
}
