using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.ImpactService.IntegrationTests;

public class ImpactCheckTests(ImpactApiFactory factory) : IClassFixture<ImpactApiFactory>
{
    private const string Url = "/api/impact-checks";
    private readonly FakeServices _others = factory.Others;
    private readonly HttpClient _machine = factory.Identity.SignInClient(factory.CreateClient(), "impact:read");

    private record Column(string Name, string Kind = "Delete");
    private record Asset(Guid Id, string Name, string OwnerTeam);
    private record Table(string? Schema, string Name, Asset[] Assets);
    private record Reason(string Kind, int Points);
    private record MissingColumn(string AssetName, string Name);
    private record Impact(string Risk, int? Score, Reason[] Reasons, Asset[] AffectedAssets, MissingColumn[] MissingColumns);
    private record Check(Table[] Tables, Impact Impact);

    private static object Change(string name, params Column[] columns) => new { schema = "public", name, columns };

    private async Task<Check> Ask(params object[] tables)
    {
        var response = await _machine.PostAsJsonAsync(Url, new { database = "shop", tables });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Check>())!;
    }

    private static string[] Affected(Check check) => [.. check.Impact.AffectedAssets.Select(a => a.Name)];

    [Fact]
    public async Task Tables_are_named_as_in_the_database_and_only_users_of_the_columns_are_affected()
    {
        var customers = _others.AddTable("shop.Customers", "Id", "Email", "Fax");
        _others.AddColumnUserOf("Sales", "Orders", customers, "Email");
        _others.AddColumnUserOf("Finance", "Billing", customers, "Id");

        var email = await Ask(Change("Customers", new Column("Email")));

        Assert.Equal(("public", "Customers"), (email.Tables[0].Schema, email.Tables[0].Name));
        Assert.Equal(new Asset(customers, "shop.Customers", "Sales"), Assert.Single(email.Tables[0].Assets));
        Assert.Equal(["Orders"], Affected(email));
        Assert.Equal(("Medium", 35), (email.Impact.Risk, email.Impact.Score));
        Assert.Contains(email.Impact.Reasons, r => r.Kind == "ColumnRemoved");

        Assert.Equal("Low", (await Ask(Change("Customers", new Column("Fax", "Rename")))).Impact.Risk);
        Assert.Equal(25, (await Ask(Change("Customers", new Column("Email", "ChangeType")))).Impact.Score);
        // Without columns the table as a whole changes.
        var whole = await Ask(Change("Customers"));
        Assert.Equal(["Billing", "Orders"], Affected(whole));
        Assert.Contains(whole.Impact.Reasons, r => r.Kind == "WholeAsset");
    }

    [Fact]
    public async Task Changes_of_the_same_table_are_added_up()
    {
        var table = _others.AddTable("shop.Twice", "Id", "Email");
        _others.AddColumnUser("twice.id", table, "Id");
        _others.AddColumnUser("twice.email", table, "Email");
        _others.AddColumnUser("twice.other", table, "Other");

        Assert.Equal(["twice.email", "twice.id"],
            Affected(await Ask(Change("Twice", new Column("Id")), Change("Twice", new Column("Email"), new Column("Id", "ChangeType")))));
        // Deleting the table is more than changing one of its columns.
        Assert.Equal(3, Affected(await Ask(Change("Twice", new Column("Id")), Change("Twice"))).Length);
    }

    [Fact]
    public async Task Unknown_table_or_column_makes_the_risk_unknown()
    {
        _others.AddTable("shop.Known", "Id");

        var table = await Ask(Change("Known", new Column("Id")), Change("Unknown"));
        Assert.Equal(("Unknown", null), (table.Impact.Risk, table.Impact.Score));
        Assert.Equal([1, 0], table.Tables.Select(t => t.Assets.Length));

        var column = await Ask(Change("Known", new Column("Fax")));
        Assert.Equal(("Unknown", null), (column.Impact.Risk, column.Impact.Score));
        Assert.Equal([new MissingColumn("shop.Known", "Fax")], column.Impact.MissingColumns);
        Assert.Equal("Unknown", (await Ask(Change("Nothing"))).Impact.Risk);
    }

    [Fact]
    public async Task Invalid_changes_are_rejected()
    {
        var table = Change("Customers");
        foreach (var body in new object[]
                 {
                     new { tables = new[] { table } }, new { database = "shop" }, new { database = "shop", tables = Array.Empty<object>() },
                     new { database = "shop", tables = new object?[] { null } }, new { database = "shop", tables = new[] { new { } } },
                     new { database = "shop", tables = Enumerable.Repeat(table, 501) },
                     new { database = "shop", tables = new[] { new { name = "Customers", columns = new object?[] { null } } } },
                     new { database = "shop", tables = new[] { new { name = "Customers", columns = new[] { new { name = "Fax" } } } } },
                     new { database = "shop", tables = new[] { new { name = "Customers", columns = new[] { new { name = "Fax", kind = "Explode" } } } } },
                     new { database = "shop", tables = new[] { new { name = "Customers", columns = new[] { new { name = "Fax", kind = 7 } } } } }
                 })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await _machine.PostAsJsonAsync(Url, body)).StatusCode);
        }
    }

    [Fact]
    public async Task Catalog_that_does_not_answer_returns_service_unavailable()
    {
        var table = _others.AddTable("shop.Broken", "Id");
        _others.Break(table, _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));

        var response = await _machine.PostAsJsonAsync(Url, new { database = "shop", tables = new[] { Change("Broken") } });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Only_programs_with_the_permission_can_ask_and_they_can_ask_nothing_else()
    {
        var body = new { database = "shop", tables = new[] { Change("Customers") } };
        async Task<HttpStatusCode> Post(HttpClient client) => (await client.PostAsJsonAsync(Url, body)).StatusCode;

        Assert.Equal(HttpStatusCode.Forbidden,
            await Post(factory.Identity.SignInClient(factory.CreateClient(), "catalog:sync", "approvals:read")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Post(factory.Identity.SignIn(factory.CreateClient())));
        Assert.Equal(HttpStatusCode.Unauthorized, await Post(factory.CreateClient()));
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _machine.GetAsync($"/api/assets/{Guid.NewGuid()}/impact")).StatusCode);
        // The catalog decides with the token of the program itself.
        await Ask(Change("Whatever"));
        Assert.Equal(_machine.DefaultRequestHeaders.Authorization, _others.Requests.Last().Headers.Authorization);
    }
}
