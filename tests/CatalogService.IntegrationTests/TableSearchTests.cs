using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.CatalogService.IntegrationTests;

public class TableSearchTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private const string Url = "/api/assets/tables/search";
    private const string Dependents = "/api/assets/dependents/search";
    private readonly HttpClient _admin = factory.CreateClientAs("Admin");
    private readonly HttpClient _machine = factory.Identity.SignInClient(factory.CreateClient(), "impact:read");
    private readonly string _database = $"shop{Guid.NewGuid():N}";

    private record Asset(Guid Id, string Name, string Type, string OwnerTeam);
    private record Table(string? Schema, string Name, Asset[] Assets);

    private async Task Import(params (string Schema, string Name)[] tables)
    {
        var response = await _admin.PostAsJsonAsync("/api/schema-imports", new
        {
            database = _database,
            relations = tables.Select(t => new
            {
                schema = t.Schema, name = t.Name, type = "Table", ownerTeam = "Sales",
                columns = new[] { new { name = "Id", dataType = "uuid" } }
            }),
            usages = Array.Empty<object>()
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private async Task<Asset> Create(string name, string type = "Table")
    {
        var response = await _admin.PostAsJsonAsync("/api/assets", new { name, type, ownerTeam = "Sales" });
        return (await response.Content.ReadFromJsonAsync<Asset>())!;
    }

    private async Task<string[][]> Search(params (string? Schema, string Name)[] tables)
    {
        var response = await _machine.PostAsJsonAsync(
            Url, new { database = _database, tables = tables.Select(t => new { schema = t.Schema, name = t.Name }) });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var found = (await response.Content.ReadFromJsonAsync<Table[]>())!;
        Assert.Equal(tables, found.Select(t => (t.Schema, t.Name)));
        return [.. found.Select(t => t.Assets.Select(a => a.Name.Replace(_database, "db")).ToArray())];
    }

    [Fact]
    public async Task Imported_tables_are_found_by_their_name_in_the_database()
    {
        await Import(("public", "Customers"), ("billing", "Customers"), ("billing", "Old_Customers"));

        var found = await Search(
            ("public", "Customers"), ("billing", "Customers"), (null, "Customers"), ("public", "customers"), ("sales", "Customers"));

        Assert.Equal(["db.Customers"], found[0]);
        Assert.Equal(["db.billing.Customers"], found[1]);
        // Without a schema nobody can tell which one is meant.
        Assert.Equal(["db.billing.Customers", "db.Customers"], found[2]);
        // PostgreSQL tells the cases apart.
        Assert.Empty(found[3]);
        Assert.Empty(found[4]);
    }

    [Fact]
    public async Task Table_is_found_after_an_admin_renamed_it_in_the_catalog()
    {
        await Import(("public", "Customers"));
        var page = await _admin.GetFromJsonAsync<Page>($"/api/assets?search={_database}");
        var name = $"Our customers {_database}";
        await _admin.PutAsJsonAsync($"/api/assets/{page!.Items[0].Id}", new { name, type = "Table", ownerTeam = "Sales" });

        Assert.Equal([["Our customers db"]], await Search(("public", "Customers")));
    }

    private record Page(Asset[] Items);

    [Fact]
    public async Task Tables_that_were_added_by_hand_are_found_by_the_name_that_an_import_would_give()
    {
        await Create($"{_database}.Orders");
        await Create($"{_database}.billing.Invoices", "View");
        await Create($"{_database}.Service", "Service");
        await Create($"{_database}x.Orders");

        var found = await Search(
            ("public", "orders"), (null, "Orders"), ("billing", "Invoices"), (null, "invoices"), ("billing", "Orders"), (null, "Service"));

        Assert.Equal([["db.Orders"], ["db.Orders"], ["db.billing.Invoices"], ["db.billing.Invoices"], [], []], found);
    }

    [Fact]
    public async Task Invalid_searches_are_rejected()
    {
        var table = new { name = "Orders" };
        foreach (var body in new object[]
                 {
                     new { tables = new[] { table } }, new { database = _database }, new { database = _database, tables = Array.Empty<object>() },
                     new { database = _database, tables = new object?[] { null } }, new { database = _database, tables = new[] { new { } } },
                     new { database = _database, tables = Enumerable.Repeat(table, 501) }
                 })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await _machine.PostAsJsonAsync(Url, body)).StatusCode);
        }
    }

    [Fact]
    public async Task Only_programs_with_the_permission_can_ask()
    {
        var search = new { database = _database, tables = new[] { new { name = "Orders" } } };
        var dependents = new { assetIds = new[] { Guid.NewGuid() } };
        var other = factory.Identity.SignInClient(factory.CreateClient(), "catalog:sync", "approvals:read");

        Assert.Equal(HttpStatusCode.OK, (await _machine.PostAsJsonAsync(Dependents, dependents)).StatusCode);
        foreach (var (url, body) in new (string, object)[] { (Url, search), (Dependents, dependents) })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(url, body)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PostAsJsonAsync(url, body)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await _admin.PostAsJsonAsync(Url, search)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _machine.GetAsync("/api/assets")).StatusCode);
    }
}
