using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.CatalogService.IntegrationTests;

public class DependencyTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private readonly HttpClient _admin = factory.CreateClientAs("Admin");
    private readonly HttpClient _user = factory.CreateClientAs("User");

    private record AssetResponse(Guid Id, string Name, string Type, string OwnerTeam);

    private async Task<Guid> Create(string name, string type = "Service")
    {
        var response = await _admin.PostAsJsonAsync("/api/assets", new { name, type, ownerTeam = "Sales" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AssetResponse>())!.Id;
    }

    private static string Url(Guid id, Guid target) => $"/api/assets/{id}/dependencies/{target}";

    private async Task Add(Guid id, Guid target) =>
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.PutAsync(Url(id, target), null)).StatusCode);

    private async Task<string[]> Names(Guid id, string direction) =>
        (await _user.GetFromJsonAsync<AssetResponse[]>($"/api/assets/{id}/{direction}"))!.Select(a => a.Name).ToArray();

    [Fact]
    public async Task Dependencies_can_be_read_in_both_directions()
    {
        var table = await Create("both.table", "Table");
        var billing = await Create("both.billing");
        var api = await Create("both.api");
        await Add(billing, table);
        await Add(api, table);
        await Add(api, billing);

        Assert.Equal(["both.api", "both.billing"], await Names(table, "dependents"));
        Assert.Equal(["both.billing", "both.table"], await Names(api, "dependencies"));
        Assert.Empty(await Names(table, "dependencies"));
    }

    [Fact]
    public async Task Only_direct_dependents_are_returned()
    {
        var table = await Create("direct.table", "Table");
        var service = await Create("direct.service");
        var report = await Create("direct.report", "Report");
        await Add(service, table);
        await Add(report, service);

        Assert.Equal(["direct.service"], await Names(table, "dependents"));
    }

    [Fact]
    public async Task Adding_and_removing_can_be_repeated()
    {
        var source = await Create("repeat.source");
        var target = await Create("repeat.target");

        await Add(source, target);
        await Add(source, target);
        Assert.Equal(["repeat.target"], await Names(source, "dependencies"));

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync(Url(source, target))).StatusCode);
        }

        Assert.Empty(await Names(source, "dependencies"));
    }

    [Fact]
    public async Task Two_assets_can_depend_on_each_other()
    {
        var first = await Create("cycle.first");
        var second = await Create("cycle.second");
        await Add(first, second);
        await Add(second, first);

        Assert.Equal(["cycle.second"], await Names(first, "dependencies"));
        Assert.Equal(["cycle.second"], await Names(first, "dependents"));
    }

    [Fact]
    public async Task Asset_cannot_depend_on_itself()
    {
        var id = await Create("self");

        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsync(Url(id, id), null)).StatusCode);
    }

    [Fact]
    public async Task Unknown_asset_returns_not_found()
    {
        var known = await Create("known");
        var unknown = Guid.NewGuid();

        foreach (var url in new[] { Url(known, unknown), Url(unknown, known) })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await _admin.PutAsync(url, null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await _admin.DeleteAsync(url)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await _user.GetAsync($"/api/assets/{unknown}/dependencies")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _user.GetAsync($"/api/assets/{unknown}/dependents")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.DeleteAsync($"/api/assets/{unknown}")).StatusCode);
    }

    [Fact]
    public async Task Only_admin_can_change_dependencies_or_delete_assets()
    {
        var source = await Create("auth.source");
        var target = await Create("auth.target");

        foreach (var (client, expected) in new[]
        {
            (_user, HttpStatusCode.Forbidden),
            (factory.CreateClient(), HttpStatusCode.Unauthorized)
        })
        {
            Assert.Equal(expected, (await client.PutAsync(Url(source, target), null)).StatusCode);
            Assert.Equal(expected, (await client.DeleteAsync(Url(source, target))).StatusCode);
            Assert.Equal(expected, (await client.DeleteAsync($"/api/assets/{source}")).StatusCode);
        }

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await factory.CreateClient().GetAsync($"/api/assets/{target}/dependents")).StatusCode);
    }

    [Fact]
    public async Task Used_asset_cannot_be_deleted_until_nothing_uses_it()
    {
        var service = await Create("delete.service");
        var table = await Create("delete.table", "Table");
        await Add(service, table);

        Assert.Equal(HttpStatusCode.Conflict, (await _admin.DeleteAsync($"/api/assets/{table}")).StatusCode);
        Assert.Equal(["delete.service"], await Names(table, "dependents"));

        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"/api/assets/{service}")).StatusCode);
        Assert.Empty(await Names(table, "dependents"));
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"/api/assets/{table}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _user.GetAsync($"/api/assets/{table}")).StatusCode);
    }
}
