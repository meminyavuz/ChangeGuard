using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

public class AuthenticationTests(ChangeRequestApiFactory factory) : IClassFixture<ChangeRequestApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    // The path does not exist: a request that passes authentication gets 404, any other gets 401.
    private async Task<HttpStatusCode> Get(string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/does-not-exist");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return (await _client.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task Token_from_identity_is_accepted() =>
        Assert.Equal(HttpStatusCode.NotFound, await Get(factory.Identity.CreateToken()));

    [Fact]
    public async Task Missing_token_returns_unauthorized() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await Get(null));

    [Fact]
    public async Task Expired_token_returns_unauthorized() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await Get(factory.Identity.CreateToken(expiresInMinutes: -5)));

    [Fact]
    public async Task Token_signed_with_another_key_returns_unauthorized()
    {
        var otherKey = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "identity-key" };

        Assert.Equal(HttpStatusCode.Unauthorized, await Get(factory.Identity.CreateToken(otherKey)));
    }

    [Fact]
    public async Task Token_with_wrong_issuer_or_audience_returns_unauthorized()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await Get(factory.Identity.CreateToken(issuer: "someone-else")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Get(factory.Identity.CreateToken(audience: "another-system")));
    }
}
