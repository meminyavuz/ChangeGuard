using ChangeGuard.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ChangeGuard.ImpactService.IntegrationTests;

public class ImpactApiFactory : WebApplicationFactory<Program>
{
    public TestIdentity Identity { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        Identity.Configure(builder);
    }
}
