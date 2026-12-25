using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.CatalogService.IntegrationTests;

public class TeamTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private readonly HttpClient _admin = factory.CreateClientAs("Admin");
    private readonly HttpClient _user = factory.CreateClientAs("User");

    private record Team(string Name, int AssetCount);
    private record Asset(Guid Id, string Name, int DependentCount);
    private record PageResponse(Asset[] Items, int TotalCount);

    private async Task<Guid> Create(string name, string ownerTeam)
    {
        var response = await _admin.PostAsJsonAsync("/api/assets", new { name, type = "Service", ownerTeam });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Asset>())!.Id;
    }

    [Fact]
    public async Task Assets_are_grouped_by_team()
    {
        var table = await Create("table", "Ödeme");
        var service = await Create("service", "ÖDEME");
        var report = await Create("report", "100%_Finance");
        await Create("other", "100 Finance");
        await Create("people", "İnsan Kaynakları");
        foreach (var user in new[] { service, report })
        {
            (await _admin.PutAsync($"/api/assets/{user}/dependencies/{table}", null)).EnsureSuccessStatusCode();
        }

        var teams = (await _user.GetFromJsonAsync<Team[]>("/api/assets/teams"))!;
        Assert.Equal([1, 1, 1, 2], teams.Select(t => t.AssetCount).Order());
        Assert.Equal("ödeme", Assert.Single(teams, t => t.AssetCount == 2).Name, ignoreCase: true);

        async Task<Asset[]> Of(string team) =>
            (await _user.GetFromJsonAsync<PageResponse>($"/api/assets?ownerTeam={Uri.EscapeDataString(team)}"))!.Items;

        Assert.Equal([("service", 0), ("table", 2)], (await Of(" ödeme ")).Select(a => (a.Name, a.DependentCount)));
        // These characters have a meaning in SQL patterns, but not here.
        Assert.Equal(["report"], (await Of("100%_Finance")).Select(a => a.Name));
        Assert.Equal(["people"], (await Of("İnsan Kaynakları")).Select(a => a.Name));
        // Only the whole name counts.
        Assert.Empty(await Of("Öde"));
        Assert.Equal(5, (await Of(" ")).Length);
        Assert.Equal(HttpStatusCode.BadRequest, (await _user.GetAsync($"/api/assets?ownerTeam={new string('a', 101)}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/assets/teams")).StatusCode);
    }
}
