using ChangeGuard.CatalogService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace ChangeGuard.CatalogService.IntegrationTests;

public class CatalogApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public TestDatabase Database { get; } = new();

    public TestIdentity Identity { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:CatalogDb", Database.ServiceConnectionString)
            .UseBroker();
        Identity.Configure(builder);
    }

    public HttpClient CreateClientAs(string role) => Identity.SignIn(CreateClient(), role: role);

    public Task InitializeAsync() => Database.StartAsync<CatalogDbContext>();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await Database.DisposeAsync();
    }
}
