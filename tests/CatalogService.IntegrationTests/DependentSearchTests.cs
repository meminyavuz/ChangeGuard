using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.CatalogService.IntegrationTests;

public class DependentSearchTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private const string Path = "/api/assets/dependents/search";
    private readonly HttpClient _admin = factory.CreateClientAs("Admin");
    private readonly HttpClient _user = factory.CreateClientAs("User");

    private record AssetResponse(Guid Id, string Name, string Type, string OwnerTeam);
    private record Usage(Guid AssetId, Guid DependsOnId);
    private record SearchResponse(AssetResponse[] Dependents, Usage[] Usages, Guid[] MissingAssetIds);

    private async Task<Guid> Create(string name, params Guid[] dependsOn)
    {
        var response = await _admin.PostAsJsonAsync("/api/assets", new { name, type = "Service", ownerTeam = "Sales" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<AssetResponse>())!.Id;
        foreach (var target in dependsOn)
        {
            var added = await _admin.PutAsync($"/api/assets/{id}/dependencies/{target}", null);
            Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
        }

        return id;
    }

    private async Task<SearchResponse> Search(params Guid[] assetIds)
    {
        var response = await _user.PostAsJsonAsync(Path, new { assetIds });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SearchResponse>())!;
    }

    [Fact]
    public async Task Direct_dependents_of_all_assets_are_returned_once_and_sorted()
    {
        var customers = await Create("search.customers");
        var orders = await Create("search.orders");
        var both = await Create("search.b-both", customers, orders);
        var one = await Create("search.a-one", orders);
        await Create("search.indirect", both);

        var result = await Search(customers, orders, orders);

        Assert.Equal(
            [new AssetResponse(one, "search.a-one", "Service", "Sales"), new AssetResponse(both, "search.b-both", "Service", "Sales")],
            result.Dependents);
        Assert.Equal(
            new HashSet<Usage> { new(both, customers), new(both, orders), new(one, orders) }, [.. result.Usages]);
        Assert.Equal(3, result.Usages.Length);
        Assert.Empty(result.MissingAssetIds);
    }

    [Fact]
    public async Task Missing_assets_are_reported()
    {
        var unused = await Create("missing.unused");
        var deleted = await Create("missing.deleted");
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"/api/assets/{deleted}")).StatusCode);

        var result = await Search(unused, deleted);

        Assert.Empty(result.Dependents);
        Assert.Equal([deleted], result.MissingAssetIds);
    }

    [Fact]
    public async Task Between_1_and_500_assets_can_be_requested()
    {
        static Guid[] Ids(int count) => Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToArray();

        Assert.Equal(500, (await Search(Ids(500))).MissingAssetIds.Length);
        foreach (var body in new object[] { new { assetIds = Ids(501) }, new { assetIds = Ids(0) }, new { } })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await _user.PostAsJsonAsync(Path, body)).StatusCode);
        }
    }

    [Fact]
    public async Task Missing_token_returns_unauthorized() =>
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await factory.CreateClient().PostAsJsonAsync(Path, new { assetIds = new[] { Guid.NewGuid() } })).StatusCode);
}
