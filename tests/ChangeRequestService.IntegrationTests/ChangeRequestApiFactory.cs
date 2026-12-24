using ChangeGuard.ChangeRequestService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

public class ChangeRequestApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public TestDatabase Database { get; } = new();

    public TestIdentity Identity { get; } = new();
    public FakeCatalog Catalog { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:ChangeRequestDb", Database.ServiceConnectionString)
            .UseSetting("Catalog:BaseUrl", "https://catalog.test")
            .UseBroker()
            .ConfigureTestServices(services => services
                .AddHttpClient("CatalogClient")
                .ConfigurePrimaryHttpMessageHandler(() => Catalog));
        Identity.Configure(builder);
    }

    public HttpClient CreateClientAs(string email, string role = "User") =>
        Identity.SignIn(CreateClient(), email, role);

    public Task InitializeAsync() => Database.StartAsync<ChangeRequestDbContext>();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await Database.DisposeAsync();
    }
}
