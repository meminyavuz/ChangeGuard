using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace ChangeGuard.CatalogService.IntegrationTests;

public class AssetTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private readonly HttpClient _admin = CreateClient(factory, "Admin");
    private readonly HttpClient _user = CreateClient(factory, "User");

    private record AssetResponse(Guid Id, string Name, string Type, string OwnerTeam);

    private static HttpClient CreateClient(CatalogApiFactory factory, string role)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", factory.CreateToken(role: role));
        return client;
    }

    private static object Body(string? name, string? type = "Table", string? ownerTeam = "Sales") =>
        new { name, type, ownerTeam };

    private async Task<AssetResponse> Create(string name, string type = "Table")
    {
        var response = await _admin.PostAsJsonAsync("/api/assets", Body(name, type));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AssetResponse>())!;
    }

    [Fact]
    public async Task Admin_creates_an_asset_that_a_user_can_read()
    {
        var response = await _admin.PostAsJsonAsync("/api/assets", Body("  SalesDb.Customers  "));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<AssetResponse>())!;
        Assert.Equal(new AssetResponse(created.Id, "SalesDb.Customers", "Table", "Sales"), created);
        Assert.Equal(created, await _user.GetFromJsonAsync<AssetResponse>(response.Headers.Location));
    }

    [Fact]
    public async Task Admin_updates_an_asset()
    {
        var asset = await Create("Update.Before");

        var response = await _admin.PutAsJsonAsync($"/api/assets/{asset.Id}", Body("Update.After", "Report", "Finance"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(
            new AssetResponse(asset.Id, "Update.After", "Report", "Finance"),
            await _user.GetFromJsonAsync<AssetResponse>($"/api/assets/{asset.Id}"));
    }

    [Fact]
    public async Task Only_admin_can_create_or_update()
    {
        var asset = await Create("Protected");
        var anonymous = factory.CreateClient();

        foreach (var (client, expected) in new[]
        {
            (_user, HttpStatusCode.Forbidden),
            (anonymous, HttpStatusCode.Unauthorized)
        })
        {
            Assert.Equal(expected, (await client.PostAsJsonAsync("/api/assets", Body("Denied"))).StatusCode);
            Assert.Equal(expected, (await client.PutAsJsonAsync($"/api/assets/{asset.Id}", Body("Denied"))).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/assets")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/assets/{asset.Id}")).StatusCode);
    }

    [Fact]
    public async Task Same_type_and_name_returns_conflict()
    {
        await Create("Billing", "Service");
        var other = await Create("Billing", "Database");

        var create = await _admin.PostAsJsonAsync("/api/assets", Body("BILLING", "Service"));
        var update = await _admin.PutAsJsonAsync($"/api/assets/{other.Id}", Body("billing", "Service"));

        Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);
    }

    public static TheoryData<string?, string?, string?> InvalidAssets => new()
    {
        { null, "Table", "Sales" },
        { "   ", "Table", "Sales" },
        { new string('a', 201), "Table", "Sales" },
        { "Invalid", null, "Sales" },
        { "Invalid", "Spaceship", "Sales" },
        { "Invalid", "Table", null },
        { "Invalid", "Table", new string('a', 101) }
    };

    [Theory]
    [MemberData(nameof(InvalidAssets))]
    public async Task Invalid_asset_returns_bad_request(string? name, string? type, string? ownerTeam)
    {
        var response = await _admin.PostAsJsonAsync("/api/assets", Body(name, type, ownerTeam));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_asset_returns_not_found()
    {
        var url = $"/api/assets/{Guid.NewGuid()}";

        Assert.Equal(HttpStatusCode.NotFound, (await _user.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.PutAsJsonAsync(url, Body("Missing"))).StatusCode);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("type=Spaceship")]
    public async Task Invalid_list_query_returns_bad_request(string query) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await _user.GetAsync($"/api/assets?{query}")).StatusCode);
}

public class AssetListTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private record AssetResponse(string Name);
    private record PageResponse(AssetResponse[] Items, int Page, int PageSize, int TotalCount);

    [Fact]
    public async Task List_is_sorted_filtered_and_paged()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", factory.CreateToken(role: "Admin"));
        foreach (var (name, type) in new[] { ("c", "Table"), ("A", "Table"), ("b", "Table"), ("aa", "Report") })
        {
            var response = await client.PostAsJsonAsync("/api/assets", new { name, type, ownerTeam = "Sales" });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        var all = await client.GetFromJsonAsync<PageResponse>("/api/assets");
        var secondPage = await client.GetFromJsonAsync<PageResponse>("/api/assets?type=Table&page=2&pageSize=2");

        Assert.Equal(["A", "aa", "b", "c"], all!.Items.Select(a => a.Name));
        Assert.Equal((1, 20, 4), (all.Page, all.PageSize, all.TotalCount));
        Assert.Equal(["c"], secondPage!.Items.Select(a => a.Name));
        Assert.Equal((2, 2, 3), (secondPage.Page, secondPage.PageSize, secondPage.TotalCount));
    }
}
