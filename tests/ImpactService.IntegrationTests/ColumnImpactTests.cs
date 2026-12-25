using System.Net.Http.Json;

namespace ChangeGuard.ImpactService.IntegrationTests;

public class ColumnImpactTests(ImpactApiFactory factory) : IClassFixture<ImpactApiFactory>
{
    private readonly FakeServices _others = factory.Others;
    private readonly HttpClient _client = factory.Identity.SignIn(factory.CreateClient());

    private record UsedColumn(string Name, DateTimeOffset? LastSeenAt);
    private record ColumnUsage(Guid AssetId, UsedColumn[] Columns, bool Unknown);
    private record AffectedAsset(string Name, int Level, Guid[] Uses, ColumnUsage[] ColumnUsages);
    private record MissingColumn(Guid AssetId, string AssetName, string Name);
    private record ImpactResponse(string Risk, AffectedAsset[] AffectedAssets, MissingColumn[] MissingColumns);

    private async Task<ImpactResponse> Analyze(params (Guid, string[])[] assets) =>
        (await _client.GetFromJsonAsync<ImpactResponse>($"/api/change-requests/{_others.AddColumnRequest(assets)}/impact"))!;

    private static (string, int)[] Levels(ImpactResponse impact) =>
        impact.AffectedAssets.Select(a => (a.Name, a.Level)).ToArray();

    [Fact]
    public async Task Only_users_of_the_column_and_their_users_are_affected()
    {
        var customers = _others.AddTable("Customers", "Id", "Email", "Fax");
        var orders = _others.AddColumnUser("Orders", customers, "Id", "Email");
        var billing = _others.AddColumnUser("Billing", customers, "Id");
        _others.AddAsset("Shop", uses: orders);
        _others.AddAsset("Invoices", uses: billing);

        var email = await Analyze((customers, ["Email"]));

        Assert.Equal([("Orders", 1), ("Shop", 2)], Levels(email));
        var usage = Assert.Single(email.AffectedAssets[0].ColumnUsages);
        Assert.Equal((customers, false), (usage.AssetId, usage.Unknown));
        Assert.Equal(("Email", 2026), (Assert.Single(usage.Columns).Name, usage.Columns[0].LastSeenAt!.Value.Year));
        Assert.Empty(email.AffectedAssets[1].ColumnUsages);

        var fax = await Analyze((customers, ["Fax"]));
        Assert.Empty(fax.AffectedAssets);
        Assert.Equal("Low", fax.Risk);
        // Without columns the table as a whole changes.
        Assert.Equal(4, (await Analyze((customers, []))).AffectedAssets.Length);
    }

    [Fact]
    public async Task Who_may_use_the_column_is_affected_and_marked()
    {
        var table = _others.AddTable("maybe.table", "Fax");
        _others.AddAsset("maybe.service", uses: table);

        var impact = await Analyze((table, ["Fax"]));

        Assert.Equal("Medium", impact.Risk);
        var usage = Assert.Single(Assert.Single(impact.AffectedAssets).ColumnUsages);
        Assert.True(usage.Unknown);
        Assert.Empty(usage.Columns);
    }

    [Fact]
    public async Task Table_that_is_affected_itself_affects_all_its_users()
    {
        var countries = _others.AddTable("reached.countries", "Code");
        var customers = _others.AddTable("reached.customers", "CountryCode", "Fax");
        _others.AddDependency(customers, countries);
        _others.AddColumnUser("reached.service", customers, "CountryCode");

        // Only the fax changes, but the country changes too, and the customers use it.
        var impact = await Analyze((customers, ["Fax"]), (countries, []));

        Assert.Equal([("reached.service", 2)], Levels(impact));
        Assert.Equal([customers], impact.AffectedAssets[0].Uses);
        Assert.Empty((await Analyze((customers, ["Fax"]))).AffectedAssets);
    }

    [Fact]
    public async Task Cycle_through_the_changed_table_ends()
    {
        var table = _others.AddTable("cycle.table", "Id", "Fax");
        var user = _others.AddColumnUser("cycle.user", table, "Fax");
        _others.AddColumnUser("cycle.other", table, "Id");
        _others.AddDependency(table, user);

        var impact = await Analyze((table, ["Fax"]));

        Assert.Equal([("cycle.user", 1), ("cycle.other", 3)], Levels(impact));
        Assert.Equal([table], impact.AffectedAssets[0].Uses);
    }

    [Fact]
    public async Task Column_missing_from_the_catalog_makes_the_risk_unknown()
    {
        var table = _others.AddTable("missing.table", "Id");

        var impact = await Analyze((table, ["Fax"]));

        Assert.Equal("Unknown", impact.Risk);
        Assert.Equal([new MissingColumn(table, "missing.table", "Fax")], impact.MissingColumns);
    }
}
