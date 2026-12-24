using ChangeGuard.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ChangeGuard.ImpactService.IntegrationTests;

public class ImpactApiFactory : WebApplicationFactory<Program>
{
    public TestIdentity Identity { get; } = new();
    public FakeServices Others { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder
            .UseEnvironment("Testing")
            .UseSetting("Catalog:BaseUrl", "https://catalog.test")
            .UseSetting("ChangeRequests:BaseUrl", "https://change-requests.test")
            .ConfigureTestServices(services =>
            {
                services.AddHttpClient("CatalogClient").ConfigurePrimaryHttpMessageHandler(() => Others);
                services.AddHttpClient("ChangeRequestClient").ConfigurePrimaryHttpMessageHandler(() => Others);
            });
        Identity.Configure(builder);
    }
}
