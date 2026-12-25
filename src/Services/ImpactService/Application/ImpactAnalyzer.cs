using ChangeGuard.ImpactService.Domain;
using ChangeGuard.ImpactService.Infrastructure.Services;
using ChangeGuard.ServiceClients;

namespace ChangeGuard.ImpactService.Application;

/// <summary>Which changed columns of an asset are used.</summary>
/// <param name="Unknown">Whether it may use all of them, because nobody knows all the columns that it uses.</param>
public record ColumnUsage(Guid AssetId, IReadOnlyList<UsedColumn> Columns, bool Unknown);

/// <param name="Uses">The changed and affected assets that it uses directly: the reason why it is affected.</param>
/// <param name="ColumnUsages">More about the used assets of which only some columns change.</param>
public record AffectedAsset(
    Guid Id,
    string Name,
    string Type,
    string OwnerTeam,
    int Level,
    IReadOnlyCollection<Guid> Uses,
    IReadOnlyList<ColumnUsage> ColumnUsages);

public record MissingAsset(Guid Id, string Name, string Type);

public record MissingColumn(Guid AssetId, string AssetName, string Name);

/// <param name="Score">Null when something is missing.</param>
public record Impact(
    RiskLevel Risk,
    int? Score,
    IReadOnlyList<RiskReason> Reasons,
    int AffectedAssetCount,
    int AffectedTeamCount,
    IReadOnlyList<AffectedAsset> AffectedAssets,
    IReadOnlyList<MissingAsset> MissingAssets,
    IReadOnlyList<MissingColumn> MissingColumns);

/// <param name="Columns">Empty when the table as a whole changes.</param>
public record TableChange(TableName Table, IReadOnlyList<ColumnChange> Columns);

/// <param name="Tables">What the catalog calls the asked tables. A table without assets makes the risk unknown.</param>
public record ImpactCheck(IReadOnlyList<FoundTable> Tables, Impact Impact);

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

            return await AnalyzeAsync(changeRequest.Assets, false, accessToken, token);
        }, cancellationToken);

    /// <summary>For programs, which know tables only by their name in the database.</summary>
    /// <exception cref="ServiceUnavailableException">A complete result could not be produced.</exception>
    public Task<ImpactCheck> AnalyzeTablesAsync(
        string database, IReadOnlyList<TableChange> changes, string clientToken, CancellationToken cancellationToken) =>
        LimitTimeAsync(async token =>
        {
            var tables = await catalog.FindTablesAsync(
                database, [.. changes.Select(c => c.Table)], clientToken, token);
            // Two changes can mean the same table. Changing it as a whole includes its columns.
            var assets = changes
                .Zip(tables, (change, table) => table.Assets.Select(asset => (Asset: asset, change.Columns)))
                .SelectMany(found => found)
                .GroupBy(found => found.Asset.Id, (id, found) => (Id: id, Found: found.ToArray()))
                .Select(g => new ChangeRequestAsset(
                    g.Id, g.Found[0].Asset.Name, g.Found[0].Asset.Type,
                    g.Found.Any(f => f.Columns.Count == 0) ? [] : [.. g.Found.SelectMany(f => f.Columns)]))
                .ToArray();

            return new ImpactCheck(
                tables, await AnalyzeAsync(assets, tables.Any(t => t.Assets.Count == 0), clientToken, token));
        }, cancellationToken);

    /// <summary>Shows what a change of one asset would affect. Returns null when the asset does not exist.</summary>
    /// <exception cref="ServiceUnavailableException">A complete result could not be produced.</exception>
    public Task<Impact?> AnalyzeAssetAsync(Guid assetId, string accessToken, CancellationToken cancellationToken) =>
        LimitTimeAsync(async token =>
        {
            var found = await FindAffectedAsync([assetId], new Dictionary<Guid, string[]>(), accessToken, token);
            return found.MissingIds.Contains(assetId) ? null : ToImpact(found.Affected, RiskReasonKind.WholeAsset, [], [], false);
        }, cancellationToken);

    private async Task<Impact> AnalyzeAsync(
        IReadOnlyList<ChangeRequestAsset> assets, bool hasUnknownTables, string accessToken, CancellationToken cancellationToken)
    {
        var columns = assets
            .Where(a => a.ColumnChanges.Count > 0)
            .ToDictionary(a => a.Id, a => a.ColumnChanges.Select(c => c.Name).Distinct().ToArray());
        var found = await FindAffectedAsync([.. assets.Select(a => a.Id)], columns, accessToken, cancellationToken);
        return ToImpact(
            found.Affected,
            MostDangerous(assets),
            [.. assets
                .Where(a => found.MissingIds.Contains(a.Id))
                .Select(a => new MissingAsset(a.Id, a.Name, a.Type))],
            [.. found.MissingColumns.Select(c => new MissingColumn(
                c.AssetId, assets.Single(a => a.Id == c.AssetId).Name, c.Name))],
            hasUnknownTables);
    }

    private static RiskReasonKind MostDangerous(IReadOnlyList<ChangeRequestAsset> assets) =>
        assets.Any(a => a.ColumnChanges.Count == 0) ? RiskReasonKind.WholeAsset
        : assets.All(a => a.ColumnChanges.All(c => c.Kind == "ChangeType")) ? RiskReasonKind.ColumnTypeChanged
        : RiskReasonKind.ColumnRemoved;

    private async Task<T> LimitTimeAsync<T>(
        Func<CancellationToken, Task<T>> analyze, CancellationToken cancellationToken)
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

    private record Findings(
        List<AffectedAsset> Affected, HashSet<Guid> MissingIds, List<AssetColumnName> MissingColumns);

    /// <param name="columns">The changed columns of the selected assets that do not change as a whole.</param>
    private async Task<Findings> FindAffectedAsync(
        HashSet<Guid> selectedIds,
        IReadOnlyDictionary<Guid, string[]> columns,
        string accessToken,
        CancellationToken cancellationToken)
    {
        var none = new Dictionary<Guid, string[]>();
        var findings = new Findings([], [], []);
        var uses = new Dictionary<Guid, (HashSet<Guid> Assets, List<ColumnUsage> Columns)>();

        // Breadth first: each asset is visited once, at its nearest level, so cycles end.
        // Of some selected assets only the users of a few columns were asked for. When such an asset is
        // affected by another one, all its users are affected, so then it is visited once more.
        var visited = new HashSet<Guid>(selectedIds.Where(id => !columns.ContainsKey(id)));
        IReadOnlyList<Guid> current = [.. selectedIds];
        for (var level = 1; current.Count > 0; level++)
        {
            var next = new List<Guid>();
            foreach (var assetIds in current.Chunk(CatalogClient.MaxAssetsPerSearch))
            {
                var result = await catalog.SearchDependentsAsync(
                    assetIds, level == 1 ? columns : none, accessToken, cancellationToken);
                findings.MissingIds.UnionWith(result.MissingAssetIds);
                findings.MissingColumns.AddRange(result.MissingColumns);
                foreach (var usage in result.Usages)
                {
                    if (!uses.TryGetValue(usage.AssetId, out var used))
                    {
                        uses[usage.AssetId] = used = ([], []);
                    }

                    used.Assets.Add(usage.DependsOnId);
                    if (usage.Columns is not null)
                    {
                        used.Columns.Add(new ColumnUsage(usage.DependsOnId, usage.Columns, usage.UnknownColumns));
                    }
                }

                foreach (var asset in result.Dependents.Where(a => visited.Add(a.Id)))
                {
                    next.Add(asset.Id);
                    if (!selectedIds.Contains(asset.Id))
                    {
                        var (usedAssets, usedColumns) = uses[asset.Id];
                        findings.Affected.Add(new AffectedAsset(
                            asset.Id, asset.Name, asset.Type, asset.OwnerTeam, level, usedAssets, usedColumns));
                    }
                }
            }

            current = next;
        }

        return findings;
    }

    private static Impact ToImpact(
        List<AffectedAsset> affected,
        RiskReasonKind change,
        List<MissingAsset> missingAssets,
        List<MissingColumn> missingColumns,
        bool hasUnknownTables)
    {
        var teamCount = affected.Select(a => a.OwnerTeam).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var uncertainCount = affected.Count(a => a.ColumnUsages.Any(u => u.Unknown));
        var risk = Risk.Evaluate(
            affected.Count, teamCount, uncertainCount, change,
            hasUnknownTables || missingAssets.Count + missingColumns.Count > 0);

        return new Impact(
            risk.Level,
            risk.Score,
            risk.Reasons,
            affected.Count,
            teamCount,
            [.. affected.OrderBy(a => a.Level).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Id)],
            missingAssets,
            missingColumns);
    }
}
