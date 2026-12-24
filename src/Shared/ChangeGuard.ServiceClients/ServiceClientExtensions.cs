using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ChangeGuard.ServiceClients;

public static class ServiceClientExtensions
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Registers a typed client whose address comes from the given setting.</summary>
    public static void AddServiceClient<TClient>(
        this WebApplicationBuilder builder, string addressSetting, TimeSpan? timeout = null)
        where TClient : class
    {
        var address = new Uri(builder.Configuration[addressSetting]
            ?? throw new InvalidOperationException($"Setting '{addressSetting}' is missing."));
        if (address.Scheme != Uri.UriSchemeHttps && !builder.Environment.IsDevelopment())
        {
            // User tokens are sent to this address.
            throw new InvalidOperationException($"Setting '{addressSetting}' must use https outside development.");
        }

        builder.Services.AddHttpClient<TClient>(client =>
        {
            client.BaseAddress = address;
            client.Timeout = timeout ?? DefaultTimeout;
        });
    }

    /// <summary>Sends the request with the token of the user. Returns null when the answer is 404.</summary>
    /// <exception cref="ServiceUnavailableException">The service gave no usable answer.</exception>
    public static async Task<T?> SendAsUserAsync<T>(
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
        catch (Exception ex) when (
            ex is HttpRequestException or JsonException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ServiceUnavailableException($"No usable answer from {http.BaseAddress}.", ex);
        }
    }
}
