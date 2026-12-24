using System.Net;

namespace ChangeGuard.ImpactService.IntegrationTests;

public class HealthTests(ImpactApiFactory factory) : IClassFixture<ImpactApiFactory>
{
    [Fact]
    public async Task Health_is_available_without_a_token()
    {
        var response = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
