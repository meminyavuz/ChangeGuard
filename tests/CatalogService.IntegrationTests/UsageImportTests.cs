using System.Net;
using System.Net.Http.Json;
using ChangeGuard.CatalogService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.IdentityModel.JsonWebTokens;

namespace ChangeGuard.CatalogService.IntegrationTests;

public class UsageImportTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>, IAsyncLifetime
{
    private const string Url = "/api/usage-imports";
    private static readonly DateTimeOffset March = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly HttpClient _admin = factory.CreateClientAs("Admin");

    // Each test has its own names, because the tests share one catalog.
    private readonly string _test = Guid.NewGuid().ToString("N");
    private string Database => $"shop{_test}";

    private record Usage(string User, string Name, string[] Columns, bool Unknown = false, string Schema = "public");
    private record Decision(string Name, Guid? AssetId = null, object? NewService = null);
    private record AssetName(Guid Id, string Name);
    private record ColumnUser(Guid Id, string Name, DateTimeOffset? LastSeenAt);
    private record Column(string Name, ColumnUser[] UsedBy);
    private record ColumnList(Column[] Columns, AssetName[] UnknownUsers, DateTimeOffset? QueriesSince, DateTimeOffset? QueriesUntil);
    private record User(string Name, bool IsDecided, AssetName? Service, AssetName? Suggestion, UsedTable[] Tables);
    private record UsedTable(Guid AssetId, string Name, string[] Columns, bool Unknown);
    private record Plan(string[] Databases, User[] Users, string[] MissingTables);
    private record Result(int AddedDependencies, int AddedColumns, AssetName[] Services);
    private record AssetPage(AssetName[] Items);
    private record UsedColumn(string Name, DateTimeOffset? LastSeenAt);
    private record AssetUsage(Guid AssetId, Guid DependsOnId, UsedColumn[]? Columns, bool UnknownColumns);
    private record MissingColumn(Guid AssetId, string Name);
    private record SearchResult(AssetName[] Dependents, AssetUsage[] Usages, Guid[] MissingAssetIds, MissingColumn[] MissingColumns);

    private Guid _customers;

    public async Task InitializeAsync()
    {
        var response = await _admin.PostAsJsonAsync("/api/schema-imports", new
        {
            database = Database,
            relations = new[]
            {
                new
                {
                    schema = "public", name = "Customers", type = "Table", ownerTeam = "Sales",
                    columns = new[] { "Id", "Email", "Fax" }.Select(name => new { name, dataType = "text" })
                }
            },
            usages = Array.Empty<object>()
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        _customers = (await _admin.GetFromJsonAsync<AssetPage>($"/api/assets?search={Database}"))!.Items.Single().Id;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task<HttpResponseMessage> Send(string url, Usage[] usages, Decision[]? users = null, DateTimeOffset? takenAt = null) =>
        _admin.PostAsJsonAsync(url, new { database = Database, since = March.AddMonths(-1), takenAt = takenAt ?? March, usages, users });

    private async Task<Result> Import(Usage[] usages, Decision[] users, DateTimeOffset? takenAt = null)
    {
        var response = await Send(Url, usages, users, takenAt);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Result>())!;
    }

    private async Task<Plan> Preview(params Usage[] usages) =>
        (await (await Send($"{Url}/preview", usages)).Content.ReadFromJsonAsync<Plan>())!;

    private async Task<Guid> CreateService(string name)
    {
        var response = await _admin.PostAsJsonAsync("/api/assets", new { name, type = "Service", ownerTeam = "Orders" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AssetName>())!.Id;
    }

    private async Task<ColumnList> Columns() => (await _admin.GetFromJsonAsync<ColumnList>($"/api/assets/{_customers}/columns"))!;

    private static ColumnUser[] UsersOf(ColumnList list, string column) => list.Columns.Single(c => c.Name == column).UsedBy;

    private async Task<SearchResult> SearchUsers(params string[] columns)
    {
        var response = await _admin.PostAsJsonAsync("/api/assets/dependents/search", new
        {
            assetIds = new[] { _customers },
            columns = new[] { new { assetId = _customers, names = columns } }
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<SearchResult>())!;
    }

    [Fact]
    public async Task Search_for_a_column_leaves_out_who_is_known_to_use_others()
    {
        var orders = await CreateService($"Order {_test}");
        var billing = await CreateService($"Billing {_test}");
        await Import(
            [new("orders", "Customers", ["Id", "Email"]), new("billing", "Customers", ["Id"])],
            [new("orders", orders), new("billing", billing)]);

        var email = await SearchUsers("Email");
        Assert.Equal([orders], email.Dependents.Select(d => d.Id));
        var usage = Assert.Single(email.Usages);
        Assert.Equal([new UsedColumn("Email", March)], usage.Columns!);
        Assert.False(usage.UnknownColumns);
        Assert.Empty(email.MissingColumns);

        var fax = await SearchUsers("Fax");
        Assert.Empty(fax.Dependents);
        Assert.Empty(fax.Usages);
        Assert.Empty(fax.MissingColumns);
    }

    [Fact]
    public async Task Search_for_a_column_keeps_who_may_use_it()
    {
        var orders = await CreateService($"Order {_test}");
        await Import([new("orders", "Customers", ["Id"], Unknown: true)], [new("orders", orders)]);
        // Somebody declared that it uses the table, and nothing more is known.
        var declared = await CreateService($"Report {_test}");
        (await _admin.PutAsync($"/api/assets/{declared}/dependencies/{_customers}", null)).EnsureSuccessStatusCode();

        var result = await SearchUsers("Fax");

        Assert.Equal(new HashSet<Guid> { orders, declared }, [.. result.Dependents.Select(d => d.Id)]);
        Assert.All(result.Usages, usage =>
        {
            Assert.True(usage.UnknownColumns);
            Assert.Empty(usage.Columns!);
        });
    }

    [Fact]
    public async Task Search_reports_columns_that_the_catalog_does_not_know() =>
        Assert.Equal([new MissingColumn(_customers, "fax")], (await SearchUsers("fax", "Email")).MissingColumns);

    [Fact]
    public async Task Import_shows_which_service_uses_which_column()
    {
        var service = await CreateService($"Order {_test}");
        Assert.Null((await Columns()).QueriesUntil);

        var result = await Import(
            [new("orders", "Customers", ["Id", "Email"]), new("orders_read", "Customers", ["Id"]), new("postgres", "Customers", ["Fax"])],
            [new("orders", service), new("orders_read", service), new("postgres")]);

        Assert.Equal((1, 2), (result.AddedDependencies, result.AddedColumns));
        Assert.Equal([service], result.Services.Select(s => s.Id));
        var list = await Columns();
        Assert.Equal([new ColumnUser(service, $"Order {_test}", March)], UsersOf(list, "Id"));
        Assert.Single(UsersOf(list, "Email"));
        // An administrator who looked at the column is not a service.
        Assert.Empty(UsersOf(list, "Fax"));
        Assert.Empty(list.UnknownUsers);
        Assert.Equal((March.AddMonths(-1), March), (list.QueriesSince, list.QueriesUntil));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Service_with_unnamed_columns_is_shown_as_unknown(bool namesOneColumn)
    {
        var service = await CreateService($"Order {_test}");

        await Import(
            [namesOneColumn ? new("orders", "Customers", ["Id"], Unknown: true) : new("orders", "Customers", [])],
            [new("orders", service)]);

        var list = await Columns();
        Assert.Equal([service], list.UnknownUsers.Select(u => u.Id));
        Assert.Equal(namesOneColumn ? 1 : 0, UsersOf(list, "Id").Length);
    }

    [Fact]
    public async Task What_is_not_seen_anymore_stays_with_its_old_date()
    {
        var service = await CreateService($"Order {_test}");
        Decision[] users = [new("orders", service)];
        await Import([new("orders", "Customers", ["Id", "Fax"])], users);

        var second = await Import([new("orders", "Customers", ["Id"])], users, March.AddMonths(2));
        // An older file arrives late, and a file claims to come from the future.
        await Import([new("orders", "Customers", ["Id"])], users, March.AddMonths(1));

        Assert.Equal((0, 0), (second.AddedDependencies, second.AddedColumns));
        var list = await Columns();
        Assert.Equal(March.AddMonths(2), Assert.Single(UsersOf(list, "Id")).LastSeenAt);
        Assert.Equal(March, Assert.Single(UsersOf(list, "Fax")).LastSeenAt);
        Assert.Equal(March.AddMonths(2), list.QueriesUntil);

        await Import([new("orders", "Customers", ["Id"])], users, DateTimeOffset.UtcNow.AddYears(1));
        Assert.True((await Columns()).QueriesUntil <= DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Repeated_import_publishes_nothing_new()
    {
        var service = await CreateService($"Order {_test}");
        for (var i = 0; i < 2; i++)
        {
            await Import([new("orders", "Customers", ["Id"])], [new("orders", service)], March.AddDays(i));
        }

        var events = await factory.Services.OutboxEventsAsync<CatalogDbContext>(service);
        Assert.Equal(["asset.created", "dependency.imported"], events.Select(e => e.Type));
        Assert.Equal(Database, events[1].Text("database"));
        Assert.Equal("orders", events[1].Body.GetProperty("users")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Preview_suggests_services_and_remembers_decisions()
    {
        // The database user has no Turkish letters and another ending.
        var service = await CreateService($"Sipariş{_test} servisi");
        await CreateService($"Twin{_test} service");
        await CreateService($"twin {_test}");
        Usage[] usages =
        [
            new($"siparis{_test}_service", "Customers", ["Id"]), new($"twin{_test}", "Customers", ["Id"]),
            new("postgres", "Customers", ["Fax"], Unknown: true), new("postgres", "Orders", ["Id"])
        ];

        var plan = await Preview(usages);

        Assert.Contains(Database, plan.Databases);
        Assert.Equal(["public.Orders"], plan.MissingTables);
        Assert.All(plan.Users, u => Assert.False(u.IsDecided));
        Assert.Equal([null, service, null], plan.Users.Select(u => u.Suggestion?.Id));
        var table = Assert.Single(plan.Users[0].Tables);
        Assert.Equal((_customers, true), (table.AssetId, table.Unknown));
        Assert.Empty((await Columns()).UnknownUsers);

        await Import(usages, [new("postgres"), new(usages[0].User, service), new(usages[1].User)]);
        plan = await Preview(usages);

        Assert.All(plan.Users, u => Assert.True(u.IsDecided));
        Assert.Equal([null, service, null], plan.Users.Select(u => u.Service?.Id));
        Assert.All(plan.Users, u => Assert.Null(u.Suggestion));
    }

    [Fact]
    public async Task New_service_can_be_created_for_several_users()
    {
        var wanted = new { name = $"Stock {_test}", ownerTeam = "Warehouse" };
        Usage[] usages = [new("stock", "Customers", ["Id"]), new("stock_read", "Customers", ["Email"])];

        var result = await Import(usages, [new("stock", NewService: wanted), new("stock_read", NewService: wanted)]);

        var service = Assert.Single(result.Services);
        Assert.Equal((wanted.name, 1), (service.Name, result.AddedDependencies));
        Assert.Equal([service.Id], UsersOf(await Columns(), "Email").Select(u => u.Id));
        // The name is taken now.
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(Url, usages, [new("stock", NewService: wanted), new("stock_read")])).StatusCode);
    }

    [Fact]
    public async Task Sync_does_not_forget_what_the_queries_showed()
    {
        var machine = factory.Identity.SignInClient(factory.CreateClient(), "catalog:sync");
        Assert.True(Guid.TryParse(new JsonWebToken(machine.DefaultRequestHeaders.Authorization!.Parameter).Subject, out _));
        async Task<Guid> Sync(params object[] uses)
        {
            var response = await machine.PutAsJsonAsync(
                "/api/catalog-sync", new { name = $"Order {_test}", type = "Service", ownerTeam = "Orders", uses });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<Synced>())!.AssetId;
        }

        var service = await Sync(new { type = "Table", name = $"{Database}.Customers" });
        Assert.Equal([service], (await Columns()).UnknownUsers.Select(u => u.Id));
        await Import([new("orders", "Customers", ["Id"])], [new("orders", service)]);
        Assert.Empty((await Columns()).UnknownUsers);

        await Sync();

        Assert.Equal([service], UsersOf(await Columns(), "Id").Select(u => u.Id));
    }

    private record Synced(Guid AssetId);

    [Fact]
    public async Task Incomplete_or_wrong_requests_are_refused()
    {
        async Task AssertRefused(string text, Usage[] usages, params Decision[] users)
        {
            var response = await Send(Url, usages, users);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(text, await response.Content.ReadAsStringAsync());
        }

        Usage usage = new("orders", "Customers", ["Id"]);
        await AssertRefused("orders", [usage]);
        await AssertRefused("Users", [usage], new Decision("orders", Guid.NewGuid()));
        await AssertRefused("Users", [usage], new Decision("orders", _customers));
        await AssertRefused("Users", [usage], new Decision("orders"), new Decision("orders"));
        await AssertRefused("Usages", [usage, usage], new Decision("orders"));
        await AssertRefused("Usages", [usage with { Columns = [""] }], new Decision("orders"));
        Assert.Null((await Columns()).QueriesUntil);

        var unknown = await _admin.PostAsJsonAsync(Url, new { database = "nobody-knows-it", takenAt = March, usages = new[] { usage } });
        Assert.Contains("Import the tables", await unknown.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Only_admins_import()
    {
        var approver = factory.CreateClientAs("Approver");
        var body = new { database = Database, takenAt = March, usages = Array.Empty<Usage>() };

        Assert.Equal(HttpStatusCode.Forbidden, (await approver.PostAsJsonAsync(Url, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await approver.PostAsJsonAsync($"{Url}/preview", body)).StatusCode);
    }
}
