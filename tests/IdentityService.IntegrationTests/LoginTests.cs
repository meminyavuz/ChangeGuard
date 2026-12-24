using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace ChangeGuard.IdentityService.IntegrationTests;

public class LoginTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string Password = "Test123!";
    private readonly HttpClient _client = factory.CreateClient();

    private record LoginResponse(string AccessToken, int ExpiresIn);
    private record MeResponse(Guid Id, string Email);

    private async Task Register(string email)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register", new { email, password = Password });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private Task<HttpResponseMessage> Login(string email, string password) =>
        _client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private async Task<string> GetToken(string email)
    {
        var response = await Login(email, Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.Equal(900, body!.ExpiresIn);
        return body.AccessToken;
    }

    private Task<HttpResponseMessage> GetMe(string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return _client.SendAsync(request);
    }

    [Fact]
    public async Task Valid_login_token_opens_protected_endpoint()
    {
        await Register("login@example.com");

        var response = await GetMe(await GetToken("login@example.com"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        Assert.Equal("login@example.com", me!.Email);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_return_unauthorized()
    {
        await Register("wrong@example.com");

        var wrongPassword = await Login("wrong@example.com", "Wrong123!");
        var unknownEmail = await Login("nobody@example.com", Password);

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
    }

    [Fact]
    public async Task Five_failed_attempts_lock_the_account()
    {
        await Register("lock@example.com");
        await GetToken("lock@example.com");

        for (var i = 0; i < 5; i++)
        {
            await Login("lock@example.com", "Wrong123!");
        }

        var response = await Login("lock@example.com", Password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Missing_token_returns_unauthorized()
    {
        var response = await GetMe(null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_with_wrong_signature_returns_unauthorized()
    {
        await Register("first@example.com");
        await Register("second@example.com");
        var first = (await GetToken("first@example.com")).Split('.');
        var second = (await GetToken("second@example.com")).Split('.');

        var response = await GetMe($"{first[0]}.{first[1]}.{second[2]}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
