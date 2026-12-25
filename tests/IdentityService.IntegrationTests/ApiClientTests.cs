using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.IdentityModel.JsonWebTokens;

namespace ChangeGuard.IdentityService.IntegrationTests;

public class ApiClientTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>, IAsyncLifetime
{
    private const string Url = "/api/clients";
    private static readonly string[] Permissions = ["approvals:read", "catalog:sync", "impact:read"];
    private readonly HttpClient _anonymous = factory.CreateClient();
    private readonly string _adminEmail = $"admin-{Guid.NewGuid():N}@example.com";
    private HttpClient _admin = null!;

    private record CreatedClient(Guid Id, string Name, string Secret);
    private record ListedClient(Guid Id, string Name, string[] Permissions, DateTimeOffset CreatedAt);
    private record SecretResponse(string Secret);
    private record TokenResponse(string AccessToken, int ExpiresIn);

    public async Task InitializeAsync() => _admin = SignedIn((await factory.CreateAdminAsync(_adminEmail)).Token);

    public Task DisposeAsync() => Task.CompletedTask;

    private HttpClient SignedIn(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<CreatedClient> Create(string name)
    {
        var response = await _admin.PostAsJsonAsync(Url, new { name, permissions = Permissions });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedClient>())!;
    }

    private Task<HttpResponseMessage> RequestToken(Guid? clientId, string? clientSecret) =>
        _anonymous.PostAsJsonAsync("/api/auth/token", new { clientId, clientSecret });

    private async Task<HttpStatusCode> TokenStatus(Guid? id, string? secret) => (await RequestToken(id, secret)).StatusCode;

    [Fact]
    public async Task Client_gets_a_short_lived_token_with_its_secret()
    {
        var client = await Create("billing-ci");

        var response = await RequestToken(client.Id, client.Secret);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<TokenResponse>())!;
        Assert.Equal(900, body.ExpiresIn);
        var token = new JsonWebToken(body.AccessToken);
        Assert.Equal(client.Id.ToString(), token.Subject);
        Assert.Equal("billing-ci", token.GetClaim("name").Value);
        Assert.Equal(Permissions, token.Claims.Where(c => c.Type == "permission").Select(c => c.Value));
        Assert.InRange(token.ValidTo, DateTime.UtcNow.AddMinutes(14), DateTime.UtcNow.AddMinutes(16));
        Assert.DoesNotContain(token.Claims, c => c.Type is "role" or "email");
    }

    [Fact]
    public async Task Token_of_a_client_is_not_accepted_where_a_user_is_expected()
    {
        var client = await Create("outsider-ci");
        var body = await (await RequestToken(client.Id, client.Secret)).Content.ReadFromJsonAsync<TokenResponse>();
        var machine = SignedIn(body!.AccessToken);

        Assert.Equal(["changeguard-clients"], new JsonWebToken(body.AccessToken).Audiences);
        Assert.Equal(HttpStatusCode.Unauthorized, (await machine.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await machine.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task Wrong_secret_and_unknown_client_get_the_same_answer()
    {
        var client = await Create("wrong-ci");
        var other = await Create("other-ci");

        Assert.Equal(HttpStatusCode.Unauthorized, await TokenStatus(client.Id, "wrong"));
        Assert.Equal(HttpStatusCode.Unauthorized, await TokenStatus(client.Id, other.Secret));
        Assert.Equal(HttpStatusCode.Unauthorized, await TokenStatus(Guid.NewGuid(), client.Secret));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(true, "")]
    [InlineData(false, "secret")]
    public async Task Incomplete_token_request_returns_bad_request(bool withId, string? secret) =>
        Assert.Equal(HttpStatusCode.BadRequest, await TokenStatus(withId ? Guid.NewGuid() : null, secret));

    [Fact]
    public async Task Renewing_the_secret_ends_the_old_one()
    {
        var client = await Create("renewed-ci");

        var response = await _admin.PostAsync($"{Url}/{client.Id}/secret", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var renewed = (await response.Content.ReadFromJsonAsync<SecretResponse>())!.Secret;
        Assert.NotEqual(client.Secret, renewed);
        Assert.Equal(HttpStatusCode.Unauthorized, await TokenStatus(client.Id, client.Secret));
        Assert.Equal(HttpStatusCode.OK, await TokenStatus(client.Id, renewed));
    }

    [Fact]
    public async Task Deleted_client_gets_no_token()
    {
        var client = await Create("deleted-ci");

        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"{Url}/{client.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await TokenStatus(client.Id, client.Secret));
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.DeleteAsync($"{Url}/{client.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.PostAsync($"{Url}/{client.Id}/secret", null)).StatusCode);
    }

    [Fact]
    public async Task Secret_is_shown_once_and_not_stored_in_readable_form()
    {
        var client = await Create("hidden-ci");

        var list = await _admin.GetStringAsync(Url);
        Assert.Contains("hidden-ci", list);
        Assert.DoesNotContain("ecret", list);
        Assert.Contains(
            (await _admin.GetFromJsonAsync<ListedClient[]>(Url))!, c => (c.Id, c.Name, string.Join(",", c.Permissions)) == (client.Id, "hidden-ci", "approvals:read,catalog:sync,impact:read"));

        var error = await Record.ExceptionAsync(() => factory.Database.ExecuteAsAdminAsync(
            $"""
            DO $$ BEGIN
                IF EXISTS (SELECT FROM "ApiClients" c WHERE c::text LIKE '%{client.Secret}%') THEN RAISE 'readable'; END IF;
            END $$
            """));
        Assert.Null(error);
    }

    [Fact]
    public async Task Only_an_admin_manages_clients()
    {
        await factory.CreateAccountAsync("plain@example.com", "Test123!");
        var login = await _anonymous.PostAsJsonAsync(
            "/api/auth/login", new { email = "plain@example.com", password = "Test123!" });
        var user = SignedIn((await login.Content.ReadFromJsonAsync<TokenResponse>())!.AccessToken);
        var id = (await Create("guarded-ci")).Id;

        foreach (var (client, expected) in new[]
                 {
                     (_anonymous, HttpStatusCode.Unauthorized),
                     (user, HttpStatusCode.Forbidden)
                 })
        {
            Assert.Equal(expected, (await client.GetAsync(Url)).StatusCode);
            Assert.Equal(expected, (await client.PostAsJsonAsync(Url, new { name = "sneaky-ci", permissions = Permissions })).StatusCode);
            Assert.Equal(expected, (await client.PostAsync($"{Url}/{id}/secret", null)).StatusCode);
            Assert.Equal(expected, (await client.DeleteAsync($"{Url}/{id}")).StatusCode);
        }
    }

    [Fact]
    public async Task Name_is_unique()
    {
        await Create("taken-ci");

        Assert.Equal(HttpStatusCode.Conflict, (await _admin.PostAsJsonAsync(Url, new { name = "taken-ci", permissions = Permissions })).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Billing-CI")]
    [InlineData("billing ci")]
    [InlineData("-billing")]
    [InlineData("billing\n")]
    public async Task Invalid_name_returns_bad_request(string? name) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PostAsJsonAsync(Url, new { name, permissions = Permissions })).StatusCode);

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("[null]")]
    [InlineData("""["approvals:read", "everything"]""")]
    public async Task Missing_or_unknown_permission_returns_bad_request(string permissions)
    {
        var body = new StringContent(
            $$"""{ "name": "greedy-ci", "permissions": {{permissions}} }""", Encoding.UTF8, "application/json");

        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PostAsync(Url, body)).StatusCode);
    }

    [Fact]
    public async Task Changes_are_published_without_the_secret()
    {
        var client = await Create("audited-ci");
        var renewed = await (await _admin.PostAsync($"{Url}/{client.Id}/secret", null)).Content.ReadFromJsonAsync<SecretResponse>();
        await _admin.DeleteAsync($"{Url}/{client.Id}");

        var events = await factory.Services.OutboxEventsAsync<IdentityDbContext>(client.Id);

        Assert.Equal(["client.created", "client.secret-renewed", "client.deleted"], events.Select(e => e.Type));
        Assert.All(events, e =>
        {
            Assert.Equal((_adminEmail, "audited-ci"), (e.ActorName, e.Text("clientName")));
            Assert.Equal(Permissions, e.Body.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
            Assert.DoesNotContain(client.Secret, e.Body.GetRawText());
            Assert.DoesNotContain(renewed!.Secret, e.Body.GetRawText());
        });
    }
}
