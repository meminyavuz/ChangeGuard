using ChangeGuard.ServiceClients;

namespace ChangeGuard.ImpactService.Infrastructure.Services;

public record CatalogAsset(Guid Id, string Name, string Type, string OwnerTeam);

public record AssetUsage(Guid AssetId, Guid DependsOnId);

public record DependentSearchResult(
    IReadOnlyList<CatalogAsset> Dependents, IReadOnlyList<AssetUsage> Usages, IReadOnlyList<Guid> MissingAssetIds);

public class CatalogClient(HttpClient http)
{
    /// <summary>The largest number of assets the catalog accepts in one search.</summary>
    public const int MaxAssetsPerSearch = 500;

    public async Task<DependentSearchResult> SearchDependentsAsync(
        IReadOnlyCollection<Guid> assetIds, string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/assets/dependents/search");
        request.Content = JsonContent.Create(new { assetIds });

        return await http.SendAsUserAsync<DependentSearchResult>(request, accessToken, cancellationToken)
            ?? throw new ServiceUnavailableException("The Catalog Service does not offer the dependent search.");
    }
}
