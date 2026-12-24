using ChangeGuard.ApprovalService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ChangeGuard.ApprovalService.IntegrationTests;

public class ApprovalApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public TestDatabase Database { get; } = new();

    public TestIdentity Identity { get; } = new();
    public FakeServices Others { get; } = new();
    public TestTraces Traces { get; } = new();

    protected virtual int RabbitMqPort => EventTestExtensions.NoBroker;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:ApprovalDb", Database.ServiceConnectionString)
            .UseSetting("ChangeRequests:BaseUrl", "https://change-requests.test")
            .UseSetting("Impact:BaseUrl", "https://impact.test")
            .UseBroker("approval_service", RabbitMqPort)
            .ConfigureTestServices(services =>
            {
                Traces.Configure(services);
                services.AddHttpClient("ChangeRequestClient").ConfigurePrimaryHttpMessageHandler(() => Others);
                services.AddHttpClient("ImpactClient").ConfigurePrimaryHttpMessageHandler(() => Others);
            });
        Identity.Configure(builder);
    }

    public HttpClient CreateClientAs(string email, string role = "User") =>
        Identity.SignIn(CreateClient(), email, role);

    public virtual Task InitializeAsync() => Database.StartAsync<ApprovalDbContext>();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await Database.DisposeAsync();
    }
}
