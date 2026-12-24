using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.CatalogService.IntegrationTests;

public class AssetSearchTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private record Asset(string Name);
    private record PageResponse(Asset[] Items, int TotalCount);

    [Fact]
    public async Task Search_finds_a_part_of_the_name()
    {
        var admin = factory.CreateClientAs("Admin");
        foreach (var (name, type) in new[] { ("Müşteri tablosu", "Table"), ("Müşteri raporu", "Report"), ("100%_x", "Table") })
        {
            var response = await admin.PostAsJsonAsync("/api/assets", new { name, type, ownerTeam = "Sales" });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        async Task<string[]> Names(string query)
        {
            var page = (await admin.GetFromJsonAsync<PageResponse>($"/api/assets?{query}"))!;
            Assert.Equal(page.Items.Length, page.TotalCount);
            return [.. page.Items.Select(a => a.Name)];
        }

        Assert.Equal(["Müşteri raporu", "Müşteri tablosu"], await Names("search=müşteri"));
        Assert.Equal(["Müşteri tablosu"], await Names("search=%20TABLO%20"));
        Assert.Equal(["Müşteri raporu"], await Names("search=müşteri&type=Report"));
        // These characters have a meaning in SQL patterns, but not here.
        Assert.Equal(["100%_x"], await Names("search=%25_"));
        Assert.Empty(await Names("search=nothing"));
        Assert.Equal(3, (await Names("search=%20")).Length);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"/api/assets?search={new string('a', 201)}")).StatusCode);
    }
}
