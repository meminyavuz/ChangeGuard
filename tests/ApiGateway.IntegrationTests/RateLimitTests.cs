using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ChangeGuard.ApiGateway.IntegrationTests;

public class RateLimitTests(GatewayFactory factory) : IClassFixture<GatewayFactory>
{
    // A new host for every test, because the counters live in its memory.
    private readonly WebApplicationFactory<Program> _limited = factory.WithWebHostBuilder(builder => builder
        .UseSetting("RateLimits:RequestsPerMinute", "4")
        .UseSetting("RateLimits:SignInsPerMinute", "2"));

    private HttpClient Client(string ip, string? email = null)
    {
        var client = _limited.CreateClient();
        client.DefaultRequestHeaders.Add(GatewayFactory.IpHeader, ip);
        return email is null ? client : factory.Identity.SignIn(client, email);
    }

    private static async Task<HttpStatusCode[]> Repeat(int count, Func<Task<HttpResponseMessage>> send)
    {
        var results = new HttpStatusCode[count];
        for (var i = 0; i < count; i++)
        {
            results[i] = (await send()).StatusCode;
        }

        return results;
    }

    [Fact]
    public async Task Sign_ins_are_limited_per_address_and_shared_by_login_and_register()
    {
        var attacker = Client("203.0.113.7");
        Task<HttpResponseMessage> Send(HttpClient client, string action) =>
            client.PostAsJsonAsync($"/api/auth/{action}", new { });

        Assert.Equal(HttpStatusCode.OK, (await Send(attacker, "login")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(attacker, "register")).StatusCode);
        var rejected = await Send(attacker, "login");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.InRange(rejected.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);

        Assert.Equal(HttpStatusCode.OK, (await Send(Client("203.0.113.8"), "login")).StatusCode);
    }

    [Theory]
    [InlineData("forgot-password")]
    [InlineData("reset-password")]
    [InlineData("token")]
    public async Task Password_resets_and_client_tokens_are_limited_like_sign_ins(string action)
    {
        var attacker = Client("203.0.113.9");

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests],
            await Repeat(3, () => attacker.PostAsJsonAsync($"/api/auth/{action}", new { })));
    }

    [Fact]
    public async Task Changing_the_address_inside_an_ipv6_network_does_not_help()
    {
        var results = new List<HttpStatusCode>();
        foreach (var ip in new[] { "2001:db8:1:2::1", "2001:db8:1:2::2", "2001:db8:1:2:ffff::3", "2001:db8:1:3::1" })
        {
            results.Add((await Client(ip).PostAsJsonAsync("/api/auth/login", new { })).StatusCode);
        }

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.OK], results);
    }

    [Fact]
    public async Task Signed_in_users_are_limited_one_by_one()
    {
        var ayse = Client("203.0.113.7", "ayse@example.com");
        var results = await Repeat(5, () => ayse.GetAsync("/api/assets"));

        Assert.Equal([.. Enumerable.Repeat(HttpStatusCode.OK, 4), HttpStatusCode.TooManyRequests], results);
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await Client("203.0.113.9", "ayse@example.com").GetAsync("/api/assets")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client("203.0.113.7", "mehmet@example.com").GetAsync("/api/assets")).StatusCode);
    }

    [Fact]
    public async Task Requests_without_a_valid_token_are_limited_per_address()
    {
        var client = Client("203.0.113.7");
        client.DefaultRequestHeaders.Authorization = new("Bearer", "not-a-token");

        Assert.Equal(
            [.. Enumerable.Repeat(HttpStatusCode.Unauthorized, 4), HttpStatusCode.TooManyRequests],
            await Repeat(5, () => client.GetAsync("/api/assets")));
        // Monitoring must keep working.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }
}
