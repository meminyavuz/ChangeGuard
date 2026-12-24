using ChangeGuard.NotificationService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ChangeGuard.NotificationService.IntegrationTests;

public class NotificationApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public TestDatabase Database { get; } = new();

    public TestIdentity Identity { get; } = new();
    public TestTraces Traces { get; } = new();

    protected virtual int RabbitMqPort => EventTestExtensions.NoBroker;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:NotificationDb", Database.ServiceConnectionString)
            .UseBroker("notification_service", RabbitMqPort)
            .ConfigureTestServices(Traces.Configure);
        Identity.Configure(builder);
    }

    public HttpClient CreateClientAs(string email, string role = "User") =>
        Identity.SignIn(CreateClient(), email, role);

    public virtual Task InitializeAsync() => Database.StartAsync<NotificationDbContext>();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await Database.DisposeAsync();
    }
}
