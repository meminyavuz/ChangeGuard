using ChangeGuard.ServiceClients;

namespace ChangeGuard.ChangeRequestService.Infrastructure.Catalog;

public record CatalogAsset(Guid Id, string Name, string Type);

public class CatalogClient(HttpClient http)
{
    /// <summary>Returns null when the asset does not exist.</summary>
    public async Task<CatalogAsset?> FindAssetAsync(Guid id, string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/assets/{id}");
        return await http.SendAsUserAsync<CatalogAsset>(request, accessToken, cancellationToken);
    }
}
