using ChangeGuard.ServiceClients;

namespace ChangeGuard.ImpactService.Infrastructure.Services;

public record CatalogAsset(Guid Id, string Name, string Type, string OwnerTeam);

/// <param name="LastSeenAt">When its queries were last seen to use it. Null when the structure of the database says so.</param>
public record UsedColumn(string Name, DateTimeOffset? LastSeenAt);

/// <param name="Columns">Which of the asked columns it is known to use. Null when no columns were asked for.</param>
/// <param name="UnknownColumns">Whether it may use the asked columns, because nobody knows all that it uses.</param>
public record AssetUsage(Guid AssetId, Guid DependsOnId, IReadOnlyList<UsedColumn>? Columns, bool UnknownColumns);

public record AssetColumnName(Guid AssetId, string Name);

public record DependentSearchResult(
    IReadOnlyList<CatalogAsset> Dependents,
    IReadOnlyList<AssetUsage> Usages,
    IReadOnlyList<Guid> MissingAssetIds,
    IReadOnlyList<AssetColumnName> MissingColumns);

/// <param name="Schema">Null when it is not known. Then the catalog looks in every schema.</param>
public record TableName(string? Schema, string Name);

/// <param name="Assets">Empty when the catalog does not know the table. Several when the schema is not clear.</param>
public record FoundTable(string? Schema, string Name, IReadOnlyList<CatalogAsset> Assets);

public class CatalogClient(HttpClient http)
{
    /// <summary>The largest number of assets the catalog accepts in one search.</summary>
    public const int MaxAssetsPerSearch = 500;

    /// <param name="columns">For assets of which only some columns matter. Of the others every user is returned.</param>
    public async Task<DependentSearchResult> SearchDependentsAsync(
        IReadOnlyCollection<Guid> assetIds,
        IReadOnlyDictionary<Guid, string[]> columns,
        string accessToken,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/assets/dependents/search");
        request.Content = JsonContent.Create(new
        {
            assetIds,
            columns = assetIds.Where(columns.ContainsKey).Select(id => new { assetId = id, names = columns[id] })
        });

        return await http.SendAsUserAsync<DependentSearchResult>(request, accessToken, cancellationToken)
            ?? throw new ServiceUnavailableException("The Catalog Service does not offer the dependent search.");
    }

    /// <summary>Answers in the order of the question. Only for programs, because users know the assets.</summary>
    public async Task<IReadOnlyList<FoundTable>> FindTablesAsync(
        string database, IReadOnlyCollection<TableName> tables, string clientToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/assets/tables/search");
        request.Content = JsonContent.Create(new { database, tables });

        return await http.SendAsUserAsync<FoundTable[]>(request, clientToken, cancellationToken)
            ?? throw new ServiceUnavailableException("The Catalog Service does not offer the table search.");
    }
}
