using ChangeGuard.ChangeRequestService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

public class ChangeRequestApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();

    public TestIdentity Identity { get; } = new();
    public FakeCatalog Catalog { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:ChangeRequestDb", _postgres.GetConnectionString())
            .UseSetting("Catalog:BaseUrl", "https://catalog.test")
            .UseBroker()
            .ConfigureTestServices(services => services
                .AddHttpClient("CatalogClient")
                .ConfigurePrimaryHttpMessageHandler(() => Catalog));
        Identity.Configure(builder);
    }

    public HttpClient CreateClientAs(string email, string role = "User") =>
        Identity.SignIn(CreateClient(), email, role);

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ChangeRequestDbContext>().Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
