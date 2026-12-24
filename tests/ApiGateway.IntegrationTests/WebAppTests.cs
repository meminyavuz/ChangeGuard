using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace ChangeGuard.ApiGateway.IntegrationTests;

public class WebAppFactory : GatewayFactory
{
    private readonly DirectoryInfo _files = Directory.CreateTempSubdirectory("changeguard-web");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        File.WriteAllText(Path.Combine(_files.FullName, "index.html"), "<title>ChangeGuard</title>");
        File.WriteAllText(Path.Combine(_files.CreateSubdirectory("assets").FullName, "app-1a2b.js"), "start()");
        builder.UseWebRoot(_files.FullName);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && _files.Exists)
        {
            _files.Delete(recursive: true);
        }
    }
}

public class WebAppTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private readonly HttpClient _visitor = factory.CreateClient();

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    // The app itself knows its pages, so every other address opens it.
    [InlineData("/change-requests")]
    [InlineData("/change-requests/0197a1b2-0000-7000-8000-000000000001?page=2")]
    public async Task Visitor_gets_the_web_app(string url)
    {
        var response = await _visitor.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.Contains("ChangeGuard", await response.Content.ReadAsStringAsync());
        // Otherwise the browser could keep an old version, whose files no longer exist.
        Assert.True(response.Headers.CacheControl!.NoCache);
    }

    [Fact]
    public async Task Files_with_a_version_in_their_name_are_cached()
    {
        var response = await _visitor.GetAsync("/assets/app-1a2b.js");

        Assert.Equal("text/javascript", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(TimeSpan.FromDays(365), response.Headers.CacheControl!.MaxAge);
        Assert.NotEqual(HttpStatusCode.OK, (await _visitor.GetAsync("/assets/old-3c4d.js")).StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/assets/app-1a2b.js")]
    [InlineData("/api/assets")]
    public async Task Browser_only_runs_our_own_files(string url)
    {
        var headers = (await _visitor.GetAsync(url)).Headers;

        var policy = Assert.Single(headers.GetValues("Content-Security-Policy"));
        Assert.Contains("default-src 'self'", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.DoesNotContain("unsafe", policy);
        Assert.Equal("nosniff", Assert.Single(headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-referrer", Assert.Single(headers.GetValues("Referrer-Policy")));
    }

    [Theory]
    [InlineData("/api/unknown")]
    [InlineData("/api")]
    [InlineData("/.well-known/openid-configuration")]
    public async Task Unknown_api_address_is_not_answered_with_the_web_app(string url)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _visitor.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClientAs("ayse@example.com").GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Only_reading_opens_the_web_app()
    {
        var response = await factory.CreateClientAs("ayse@example.com").PostAsync("/change-requests", null);

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
    }
}
