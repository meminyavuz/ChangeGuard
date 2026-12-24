using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace ChangeGuard.ImpactService.Infrastructure.Services;

internal static class JsonRequests
{
    /// <summary>Sends the request with the token of the user. Returns null when the answer is 404.</summary>
    public static async Task<T?> SendAsync<T>(
        this HttpClient http, HttpRequestMessage request, string accessToken, CancellationToken cancellationToken)
        where T : class
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new JsonException("The response body is empty.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            throw new ServiceUnavailableException($"No usable answer from {http.BaseAddress}.", ex);
        }
    }
}
