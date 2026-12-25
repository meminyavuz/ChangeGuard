using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChangeGuard.CatalogService.Infrastructure.Persistence;
using ChangeGuard.Testing;

namespace ChangeGuard.CatalogService.IntegrationTests;

public class SchemaImportTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private const string Url = "/api/schema-imports";
    private readonly HttpClient _admin = factory.CreateClientAs("Admin");

    // Each test has its own database name, because the tests share one catalog.
    private readonly string _database = $"shop{Guid.NewGuid():N}";

    private record Column(string Name, string DataType = "text");
    private record Relation(string Name, Column[] Columns, string Type = "Table", string Schema = "public", string? OwnerTeam = "Sales");
    private record Usage(string Name, string UsesName, string[]? Columns, string Schema = "public", string UsesSchema = "public");

    private record AssetName(Guid Id, string Name);
    private record Created(string Schema, string Table, string Name, string Type, int ColumnCount);
    private record Changed(
        Guid AssetId, string Name, string Type, bool TypeChanged, string[] AddedColumns, string[] RemovedColumns, string[] ChangedColumns);
    private record Result(
        Created[] Created, Changed[] Changed, int UnchangedCount, AssetName[] Missing,
        int AddedDependencies, int UpdatedDependencies, int RemovedDependencies);
    private record Asset(Guid Id, string Name, string Type, string OwnerTeam);
    private record AssetPage(Asset[] Items, int TotalCount);
    private record ColumnUse(string Name, string DataType, AssetName[] UsedBy);
    private record Columns(ColumnUse[] Items, AssetName[] UnknownUsers);

    private static readonly Relation Customers = new("Customers", [new("Id", "uuid"), new("Email"), new("Fax")]);
    private static readonly Relation Orders = new("Orders", [new("Id", "uuid"), new("CustomerId", "uuid")]);
    private static readonly Relation Report = new("customer_report", [new("Email")], "View", "billing", "Finance");
    private static readonly Usage OrdersUse = new("Orders", "Customers", ["Id"]);
    private static readonly Usage ReportUses = new("customer_report", "Customers", ["Email"], "billing");

    private Task<HttpResponseMessage> Send(string url, Relation[] relations, params Usage[] usages) =>
        _admin.PostAsJsonAsync(url, new { database = _database, relations, usages });

    private async Task<Result> Import(Relation[] relations, params Usage[] usages)
    {
        var response = await Send(Url, relations, usages);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Result>())!;
    }

    private async Task<Asset[]> Assets() =>
        (await _admin.GetFromJsonAsync<AssetPage>($"/api/assets?search={_database}"))!.Items;

    private async Task<Asset> Find(string name) => (await Assets()).Single(a => a.Name == $"{_database}.{name}");

    private async Task<Columns> ColumnsOf(Guid id)
    {
        var body = await _admin.GetFromJsonAsync<JsonElement>($"/api/assets/{id}/columns");
        return new Columns(
            body.GetProperty("columns").Deserialize<ColumnUse[]>(JsonSerializerOptions.Web)!,
            body.GetProperty("unknownUsers").Deserialize<AssetName[]>(JsonSerializerOptions.Web)!);
    }

    private async Task<string[]> UsersOf(Guid id, string column) =>
        [.. (await ColumnsOf(id)).Items.Single(c => c.Name == column).UsedBy.Select(u => u.Name)];

    [Fact]
    public async Task Preview_shows_the_same_as_the_import_but_saves_nothing()
    {
        Relation[] relations = [Customers, Orders, Report];
        var response = await Send($"{Url}/preview", relations, OrdersUse, ReportUses);
        var preview = (await response.Content.ReadFromJsonAsync<Result>())!;

        Assert.Empty(await Assets());
        Assert.Equal(3, preview.Created.Length);
        Assert.Contains(new Created("billing", "customer_report", $"{_database}.billing.customer_report", "View", 1), preview.Created);
        Assert.Equal(2, preview.AddedDependencies);
        Assert.Equivalent(preview, await Import(relations, OrdersUse, ReportUses), strict: true);
    }

    [Fact]
    public async Task Import_saves_tables_columns_and_who_uses_them()
    {
        await Import([Customers, Orders, Report], OrdersUse, ReportUses);

        var customers = await Find("Customers");
        Assert.Equal(("Table", "Sales"), (customers.Type, customers.OwnerTeam));
        var report = await Find("billing.customer_report");
        Assert.Equal(("View", "Finance"), (report.Type, report.OwnerTeam));

        var columns = await ColumnsOf(customers.Id);
        Assert.Equal(["Id", "Email", "Fax"], columns.Items.Select(c => c.Name));
        Assert.Equal("uuid", columns.Items[0].DataType);
        Assert.Equal([$"{_database}.Orders"], columns.Items[0].UsedBy.Select(u => u.Name));
        Assert.Equal([report.Id], columns.Items[1].UsedBy.Select(u => u.Id));
        Assert.Empty(columns.Items[2].UsedBy);
        Assert.Empty(columns.UnknownUsers);
    }

    [Fact]
    public async Task Repeated_import_changes_nothing()
    {
        await Import([Customers, Orders], OrdersUse);
        var id = (await Find("Customers")).Id;

        var result = await Import([Orders, Customers], OrdersUse);

        Assert.Equal(2, result.UnchangedCount);
        Assert.Empty(result.Created);
        Assert.Empty(result.Changed);
        Assert.Equal(0, result.AddedDependencies + result.UpdatedDependencies + result.RemovedDependencies);
        var published = Assert.Single(await factory.Services.OutboxEventsAsync<CatalogDbContext>(id));
        Assert.Equal(("asset.imported", _database), (published.Type, published.Text("database")));
        Assert.Equal(2, published.Body.GetProperty("created").GetArrayLength());
    }

    [Fact]
    public async Task Changes_in_the_database_reach_the_catalog()
    {
        await Import([Customers, Orders, Report], OrdersUse, ReportUses);
        var customers = await Find("Customers");

        var result = await Import(
            [Customers with { Columns = [new("Id", "bigint"), new("Email"), new("Phone")], OwnerTeam = "Another team" }, Orders, Report],
            ReportUses with { Columns = ["Email", "Phone"] });

        var changed = Assert.Single(result.Changed);
        Assert.Equal((customers.Id, false), (changed.AssetId, changed.TypeChanged));
        Assert.Equal(["Phone"], changed.AddedColumns);
        Assert.Equal(["Fax"], changed.RemovedColumns);
        Assert.Equal(["Id"], changed.ChangedColumns);
        Assert.Equal((2, 0, 1, 1), (result.UnchangedCount, result.AddedDependencies, result.UpdatedDependencies, result.RemovedDependencies));
        Assert.Equal(["Id", "Email", "Phone"], (await ColumnsOf(customers.Id)).Items.Select(c => c.Name));
        Assert.Equal([$"{_database}.billing.customer_report"], await UsersOf(customers.Id, "Phone"));
        Assert.Empty(await UsersOf(customers.Id, "Id"));
        // The catalog decides about teams, not the file.
        Assert.Equal("Sales", (await Find("Customers")).OwnerTeam);
    }

    [Fact]
    public async Task Table_that_is_gone_is_reported_but_stays()
    {
        await Import([Customers, Orders], OrdersUse);

        var result = await Import([Orders]);

        Assert.Equal([$"{_database}.Customers"], result.Missing.Select(a => a.Name));
        Assert.Equal(2, (await Assets()).Length);
    }

    [Fact]
    public async Task Table_can_be_renamed_in_the_catalog_and_can_become_a_view()
    {
        await Import([Customers]);
        var customers = await Find("Customers");
        var name = $"Müşteriler {_database}";
        await _admin.PutAsJsonAsync($"/api/assets/{customers.Id}", new { name, type = "Table", ownerTeam = "Sales" });

        var result = await Import([Customers with { Type = "View" }]);

        Assert.True(Assert.Single(result.Changed).TypeChanged);
        Assert.Empty(result.Missing);
        Assert.Equal([(customers.Id, name, "View")], (await Assets()).Select(a => (a.Id, a.Name, a.Type)));
    }

    [Fact]
    public async Task Asset_that_was_added_by_hand_gets_its_columns()
    {
        var response = await _admin.PostAsJsonAsync(
            "/api/assets", new { name = $"{_database}.CUSTOMERS", type = "Table", ownerTeam = "Support" });
        var id = (await response.Content.ReadFromJsonAsync<Asset>())!.Id;

        // The team is only needed for a new table.
        var result = await Import([Customers with { OwnerTeam = null }]);

        Assert.Equal(id, Assert.Single(result.Changed).AssetId);
        Assert.Equal(3, (await ColumnsOf(id)).Items.Length);
        Assert.Equal("Support", Assert.Single(await Assets()).OwnerTeam);
    }

    [Fact]
    public async Task Unknown_columns_are_not_shown_as_unused()
    {
        // One of two uses is not known, so the whole dependency is not known.
        await Import([Customers, Orders], OrdersUse, OrdersUse with { Columns = null });

        var columns = await ColumnsOf((await Find("Customers")).Id);
        Assert.Equal([$"{_database}.Orders"], columns.UnknownUsers.Select(u => u.Name));
        Assert.All(columns.Items, c => Assert.Empty(c.UsedBy));
    }

    [Fact]
    public async Task Several_foreign_keys_become_one_dependency()
    {
        var result = await Import([Customers, Orders], OrdersUse, OrdersUse with { Columns = ["Email"] });

        Assert.Equal(1, result.AddedDependencies);
        var id = (await Find("Customers")).Id;
        Assert.Equal([$"{_database}.Orders"], await UsersOf(id, "Id"));
        Assert.Equal([$"{_database}.Orders"], await UsersOf(id, "Email"));
    }

    [Fact]
    public async Task Dependency_that_an_admin_confirmed_is_kept()
    {
        await Import([Customers, Orders], OrdersUse);
        var (customers, orders) = (await Find("Customers"), await Find("Orders"));
        Assert.Equal(HttpStatusCode.NoContent,
            (await _admin.PutAsync($"/api/assets/{orders.Id}/dependencies/{customers.Id}", null)).StatusCode);

        Assert.Equal(0, (await Import([Customers, Orders], OrdersUse)).UpdatedDependencies);
        Assert.Equal(0, (await Import([Customers, Orders])).RemovedDependencies);

        // The admin can mean more than the foreign key.
        Assert.Equal([orders.Id], (await ColumnsOf(customers.Id)).UnknownUsers.Select(u => u.Id));
    }

    [Fact]
    public async Task New_table_without_a_team_is_refused()
    {
        var response = await Send(Url, [Customers with { OwnerTeam = " " }, Orders]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("OwnerTeam", await response.Content.ReadAsStringAsync());
        Assert.Empty(await Assets());
    }

    [Fact]
    public async Task Wrong_files_are_refused()
    {
        async Task AssertRefused(string field, Relation[] relations, params Usage[] usages)
        {
            foreach (var url in new[] { Url, $"{Url}/preview" })
            {
                var response = await Send(url, relations, usages);
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                Assert.Contains(field, await response.Content.ReadAsStringAsync());
            }
        }

        await AssertRefused("Relations", []);
        await AssertRefused("Relations", [null!]);
        await AssertRefused("DuplicateNames", [Customers, Customers with { Name = "customers" }]);
        await AssertRefused("Relations", [Customers with { Columns = [new("Id"), new("Id")] }]);
        await AssertRefused("Relations", [Orders], OrdersUse);
        await AssertRefused("Relations", [Customers], new Usage("Customers", "Customers", ["Id"]));
        Assert.Empty(await Assets());
    }

    [Fact]
    public async Task Only_admins_import_and_everybody_reads_the_columns()
    {
        await Import([Customers]);
        var id = (await Find("Customers")).Id;
        var approver = factory.CreateClientAs("Approver");
        var body = new { database = _database, relations = new[] { Orders }, usages = Array.Empty<Usage>() };

        Assert.Equal(HttpStatusCode.Forbidden, (await approver.PostAsJsonAsync(Url, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await approver.PostAsJsonAsync($"{Url}/preview", body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await approver.GetAsync($"/api/assets/{id}/columns")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await approver.GetAsync($"/api/assets/{Guid.NewGuid()}/columns")).StatusCode);
    }
}
