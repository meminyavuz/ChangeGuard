using ChangeGuard.ApprovalService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace ChangeGuard.ApprovalService.IntegrationTests;

public class ApprovalApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();

    public TestIdentity Identity { get; } = new();
    public FakeServices Others { get; } = new();

    protected virtual int RabbitMqPort => EventTestExtensions.NoBroker;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:ApprovalDb", _postgres.GetConnectionString())
            .UseSetting("ChangeRequests:BaseUrl", "https://change-requests.test")
            .UseSetting("Impact:BaseUrl", "https://impact.test")
            .UseBroker(RabbitMqPort)
            .ConfigureTestServices(services =>
            {
                services.AddHttpClient("ChangeRequestClient").ConfigurePrimaryHttpMessageHandler(() => Others);
                services.AddHttpClient("ImpactClient").ConfigurePrimaryHttpMessageHandler(() => Others);
            });
        Identity.Configure(builder);
    }

    public HttpClient CreateClientAs(string email, string role = "User") =>
        Identity.SignIn(CreateClient(), email, role);

    public virtual async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApprovalDbContext>().Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
