using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ChangeGuard.IdentityService.IntegrationTests;

public class SigningKeyTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private record Metadata(string Issuer, string Jwks_uri);
    private record LoginResponse(string AccessToken);

    [Fact]
    public async Task Published_key_validates_an_issued_token()
    {
        var account = new { email = "keys@example.com", password = "Test123!" };
        (await _client.PostAsJsonAsync("/api/auth/register", account)).EnsureSuccessStatusCode();
        var login = await _client.PostAsJsonAsync("/api/auth/login", account);
        var token = (await login.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken;

        var metadata = await _client.GetFromJsonAsync<Metadata>("/.well-known/openid-configuration");
        var keys = new JsonWebKeySet(await _client.GetStringAsync(metadata!.Jwks_uri));
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = metadata.Issuer,
            ValidAudience = "changeguard",
            IssuerSigningKeys = keys.GetSigningKeys()
        });

        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.Equal(Assert.Single(keys.Keys).Kid, new JsonWebToken(token).Kid);
    }

    [Fact]
    public async Task Published_key_contains_only_public_fields()
    {
        var json = await _client.GetFromJsonAsync<JsonElement>("/.well-known/jwks.json");

        var key = Assert.Single(json.GetProperty("keys").EnumerateArray());
        Assert.Equal(["alg", "e", "kid", "kty", "n", "use"], key.EnumerateObject().Select(p => p.Name).Order());
    }
}
