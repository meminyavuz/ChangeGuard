using ChangeGuard.ServiceClients;

namespace ChangeGuard.ChangeRequestService.Infrastructure.Catalog;

public record CatalogAsset(Guid Id, string Name, string Type);

public record CatalogColumn(string Name, string DataType);

public record CatalogColumns(IReadOnlyList<CatalogColumn> Columns);

public class CatalogClient(HttpClient http)
{
    /// <summary>Returns null when the asset does not exist.</summary>
    public async Task<CatalogAsset?> FindAssetAsync(Guid id, string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/assets/{id}");
        return await http.SendAsUserAsync<CatalogAsset>(request, accessToken, cancellationToken);
    }

    /// <summary>Returns null when the asset does not exist.</summary>
    public async Task<CatalogColumns?> FindColumnsAsync(Guid id, string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/assets/{id}/columns");
        return await http.SendAsUserAsync<CatalogColumns>(request, accessToken, cancellationToken);
    }
}
