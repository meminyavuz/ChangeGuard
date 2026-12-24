using ChangeGuard.NotificationService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace ChangeGuard.NotificationService.IntegrationTests;

public class NotificationApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();

    public TestIdentity Identity { get; } = new();

    // Nothing listens on this port: the service must work without a broker.
    protected virtual int RabbitMqPort => 1;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:NotificationDb", _postgres.GetConnectionString())
            .UseSetting("RabbitMq:Host", "127.0.0.1")
            .UseSetting("RabbitMq:Port", RabbitMqPort.ToString())
            .UseSetting("RabbitMq:UserName", "test")
            .UseSetting("RabbitMq:Password", "test");
        Identity.Configure(builder);
    }

    public HttpClient CreateClientAs(string email, string role = "User") =>
        Identity.SignIn(CreateClient(), email, role);

    public virtual async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotificationDbContext>().Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
