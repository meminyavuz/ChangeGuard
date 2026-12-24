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

    protected virtual int RabbitMqPort => EventTestExtensions.NoBroker;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:NotificationDb", _postgres.GetConnectionString())
            .UseBroker(RabbitMqPort);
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
