using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

public class HealthTests(ChangeRequestApiFactory factory) : IClassFixture<ChangeRequestApiFactory>
{
    [Fact]
    public async Task Reachable_database_returns_ok()
    {
        var response = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Unreachable_database_returns_service_unavailable()
    {
        using var broken = factory.WithWebHostBuilder(builder => builder.UseSetting(
            "ConnectionStrings:ChangeRequestDb", "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2"));

        var response = await broken.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}
