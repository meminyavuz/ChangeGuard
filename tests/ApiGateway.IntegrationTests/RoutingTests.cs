using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;

namespace ChangeGuard.ApiGateway.IntegrationTests;

public class RoutingTests(GatewayFactory factory) : IClassFixture<GatewayFactory>
{
    private const string Id = "01a2a89c-f2ed-7ad7-9771-4093d0f0d9dd";

    [Theory]
    [InlineData("GET", "/api/auth/me", "identity")]
    [InlineData("GET", "/api/users", "identity")]
    [InlineData("PUT", $"/api/users/{Id}/roles/Approver", "identity")]
    [InlineData("GET", "/api/clients", "identity")]
    [InlineData("POST", $"/api/clients/{Id}/secret", "identity")]
    [InlineData("GET", "/api/assets", "catalog")]
    [InlineData("PUT", $"/api/assets/{Id}/dependencies/{Id}", "catalog")]
    [InlineData("POST", "/api/assets/dependents/search", "catalog")]
    [InlineData("POST", "/api/schema-imports", "catalog")]
    [InlineData("POST", "/api/schema-imports/preview", "catalog")]
    [InlineData("POST", "/api/usage-imports", "catalog")]
    [InlineData("POST", "/api/usage-imports/preview", "catalog")]
    [InlineData("GET", "/api/change-requests?page=2&pageSize=5", "change-requests")]
    [InlineData("DELETE", $"/api/change-requests/{Id}/assets/{Id}", "change-requests")]
    [InlineData("POST", $"/api/change-requests/{Id}/submit", "change-requests")]
    [InlineData("GET", $"/api/change-requests/{Id}/impact", "impact")]
    [InlineData("GET", $"/api/assets/{Id}/impact", "impact")]
    [InlineData("POST", $"/api/change-requests/{Id}/approval", "approvals")]
    [InlineData("POST", $"/api/change-requests/{Id}/approval/approve", "approvals")]
    [InlineData("GET", "/api/approvals?status=Pending", "approvals")]
    [InlineData("PUT", $"/api/notifications/{Id}/read", "notifications")]
    [InlineData("PUT", "/api/notifications/read", "notifications")]
    [InlineData("DELETE", $"/api/team-subscriptions/{Id}", "notifications")]
    [InlineData("GET", "/api/audit-entries?type=role.granted", "audit")]
    public async Task Request_reaches_the_right_service_with_the_token_of_the_user(string method, string url, string service)
    {
        var client = factory.CreateClientAs("ayse@example.com");

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var received = (await response.Content.ReadFromJsonAsync<ForwardedRequest>())!;
        Assert.Equal((service, method, url), (received.Service, received.Method, received.PathAndQuery));
        Assert.Equal(client.DefaultRequestHeaders.Authorization!.Parameter, received.Token);
        // Services build links from the host, and these must point to the gateway.
        Assert.Equal("localhost", received.Host);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient()
            .SendAsync(new HttpRequestMessage(new HttpMethod(method), url))).StatusCode);
    }

    [Theory]
    [InlineData("login")]
    [InlineData("register")]
    [InlineData("confirm")]
    [InlineData("forgot-password")]
    [InlineData("reset-password")]
    [InlineData("token")]
    public async Task Signing_in_needs_no_token(string action)
    {
        var response = await factory.CreateClient().PostAsJsonAsync($"/api/auth/{action}", new { email = "ayse@example.com" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var received = (await response.Content.ReadFromJsonAsync<ForwardedRequest>())!;
        Assert.Equal(("identity", $"/api/auth/{action}"), (received.Service, received.PathAndQuery));
        Assert.Contains("ayse@example.com", received.Body);
    }

    [Fact]
    public async Task Machine_with_the_permission_reaches_the_catalog_sync()
    {
        var machine = factory.Identity.SignInClient(factory.CreateClient(), "catalog:sync");

        var response = await machine.PutAsJsonAsync("/api/catalog-sync", new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("catalog", (await response.Content.ReadFromJsonAsync<ForwardedRequest>())!.Service);
        Assert.Equal(HttpStatusCode.Unauthorized, (await machine.GetAsync("/api/assets")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden, (await machine.GetAsync($"/api/change-requests/{Id}/approval/status")).StatusCode);
        var other = factory.Identity.SignInClient(factory.CreateClient(), "approvals:read");
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync("/api/catalog-sync", new { })).StatusCode);
    }

    [Fact]
    public async Task Machine_with_the_permission_reaches_the_impact_check_but_not_the_catalog()
    {
        var machine = factory.Identity.SignInClient(factory.CreateClient(), "impact:read");

        var response = await machine.PostAsJsonAsync("/api/impact-checks", new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("impact", (await response.Content.ReadFromJsonAsync<ForwardedRequest>())!.Service);
        var other = factory.Identity.SignInClient(factory.CreateClient(), "catalog:sync", "approvals:read");
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync("/api/impact-checks", new { })).StatusCode);
        foreach (var url in new[] { "/api/assets/tables/search", "/api/assets/dependents/search" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await machine.PostAsJsonAsync(url, new { })).StatusCode);
        }
    }

    [Fact]
    public async Task Machine_only_reaches_the_approval_status()
    {
        const string status = $"/api/change-requests/{Id}/approval/status";
        var machine = factory.Identity.SignInClient(factory.CreateClient(), "approvals:read");

        var response = await machine.GetAsync(status);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var received = (await response.Content.ReadFromJsonAsync<ForwardedRequest>())!;
        Assert.Equal(("approvals", status), (received.Service, received.PathAndQuery));
        Assert.Equal(machine.DefaultRequestHeaders.Authorization!.Parameter, received.Token);

        var powerless = factory.Identity.SignInClient(factory.CreateClient());
        Assert.Equal(HttpStatusCode.Forbidden, (await powerless.GetAsync(status)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClientAs("ayse@example.com").GetAsync(status)).StatusCode);
        foreach (var url in new[]
                 {
                     $"/api/change-requests/{Id}/approval", $"/api/change-requests/{Id}", $"/api/change-requests/{Id}/status",
                     "/api/assets", "/api/approvals", "/api/audit-entries", "/api/clients", "/api/auth/me"
                 })
        {
            Assert.Equal((url, HttpStatusCode.Unauthorized), (url, (await machine.GetAsync(url)).StatusCode));
        }
    }

    [Theory]
    [InlineData("/.well-known/jwks.json")]
    [InlineData("/api/change-requestsx")]
    [InlineData("/")]
    public async Task Other_addresses_are_not_forwarded(string url) =>
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClientAs("ayse@example.com", "Admin").GetAsync(url)).StatusCode);

    [Fact]
    public async Task Unreachable_service_returns_bad_gateway() =>
        Assert.Equal(HttpStatusCode.BadGateway,
            (await factory.CreateClientAs("ayse@example.com").GetAsync("/api/audit-entries?down=true")).StatusCode);

    [Fact]
    public async Task Health_needs_no_token() =>
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/health")).StatusCode);

    [Theory]
    [InlineData("")]
    [InlineData("http://catalog.test")]
    public void Service_address_must_be_set_and_use_https(string address)
    {
        using var broken = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ReverseProxy:Clusters:catalog:Destinations:default:Address", address));

        var error = Assert.ThrowsAny<InvalidOperationException>(() => broken.CreateClient());
        Assert.Contains("catalog", error.Message);
    }
}
