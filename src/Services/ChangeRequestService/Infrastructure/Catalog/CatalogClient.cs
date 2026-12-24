using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace ChangeGuard.ChangeRequestService.Infrastructure.Catalog;

public record CatalogAsset(Guid Id, string Name, string Type);

public class CatalogUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public class CatalogClient(HttpClient http)
{
    /// <summary>Returns null when the asset does not exist.</summary>
    /// <exception cref="CatalogUnavailableException">The Catalog Service gave no usable answer.</exception>
    public async Task<CatalogAsset?> FindAssetAsync(Guid id, string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/assets/{id}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<CatalogAsset>(cancellationToken)
                ?? throw new JsonException("The response body is empty.");
        }
        catch (Exception ex) when (
            ex is HttpRequestException or JsonException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new CatalogUnavailableException("The Catalog Service gave no usable answer.", ex);
        }
    }
}
