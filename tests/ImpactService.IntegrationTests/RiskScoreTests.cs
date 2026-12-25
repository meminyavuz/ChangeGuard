using System.Net.Http.Json;

namespace ChangeGuard.ImpactService.IntegrationTests;

public class RiskScoreTests(ImpactApiFactory factory) : IClassFixture<ImpactApiFactory>
{
    private readonly FakeServices _others = factory.Others;
    private readonly HttpClient _client = factory.Identity.SignIn(factory.CreateClient());

    private record Reason(string Kind, int? Count, int Points);
    private record ImpactResponse(string Risk, int? Score, Reason[] Reasons);

    private async Task<ImpactResponse> Analyze(string kind, params (Guid, string[])[] assets) =>
        (await _client.GetFromJsonAsync<ImpactResponse>(
            $"/api/change-requests/{_others.AddColumnRequest(kind, assets)}/impact"))!;

    [Theory]
    [InlineData("Delete", "ColumnRemoved", 20)]
    [InlineData("Rename", "ColumnRemoved", 20)]
    [InlineData("ChangeType", "ColumnTypeChanged", 10)]
    public async Task Score_is_the_sum_of_its_reasons(string kind, string reason, int points)
    {
        var table = _others.AddTable("Customers", "Email");
        _others.AddColumnUser("Orders", table, "Email");
        _others.AddAsset("Reader", "Finance", table);

        var impact = await Analyze(kind, (table, ["Email"]));

        Assert.Equal(("High", 50 + points), (impact.Risk, impact.Score));
        Assert.Equal(
            new HashSet<Reason>
            {
                new("AffectedTeams", 2, 30), new("AffectedAssets", 2, 10), new(reason, null, points), new("UnknownColumns", 1, 10)
            },
            [.. impact.Reasons]);
        Assert.Equal(impact.Reasons.Select(r => r.Points).OrderDescending(), impact.Reasons.Select(r => r.Points));
    }

    [Fact]
    public async Task Change_that_affects_nobody_has_no_points()
    {
        var table = _others.AddTable("Unused", "Fax");

        var impact = await Analyze("Delete", (table, ["Fax"]));

        Assert.Equal(("Low", 0), (impact.Risk, impact.Score));
        Assert.Empty(impact.Reasons);
    }

    [Fact]
    public async Task Whole_asset_counts_more_than_a_changed_type_and_the_score_ends_at_100()
    {
        var table = _others.AddTable("Large", "Total");
        for (var i = 0; i < 12; i++)
        {
            _others.AddAsset($"Large{i}", $"Team{i}", table);
        }

        var impact = await Analyze("ChangeType", (table, ["Total"]), (_others.AddTable("Whole"), []));

        Assert.Equal(("High", 100), (impact.Risk, impact.Score));
        Assert.Contains(new Reason("WholeAsset", null, 20), impact.Reasons);
    }

    /// <summary>The rule from before the score existed: such a change always needs two approvals.</summary>
    [Theory]
    [InlineData(2, 2)]
    [InlineData(6, 1)]
    public async Task Two_teams_or_six_assets_are_always_a_high_risk(int assets, int teams)
    {
        var table = _others.AddTable("Floor", "Total");
        for (var i = 0; i < assets; i++)
        {
            _others.AddColumnUserOf($"Team{i % teams}", $"Floor{i}", table, "Total");
        }

        var impact = await Analyze("ChangeType", (table, ["Total"]));

        Assert.Equal(("High", 50), (impact.Risk, impact.Score));
    }

    [Theory]
    [InlineData(1, "Unknown")]
    [InlineData(2, "High")]
    public async Task Missing_column_leaves_no_score(int teams, string risk)
    {
        var table = _others.AddTable("Changed", "Id");
        for (var i = 0; i < teams; i++)
        {
            _others.AddAsset($"Changed{i}", $"Team{i}", table);
        }

        var impact = await Analyze("Delete", (table, ["Fax"]));

        Assert.Equal((risk, (int?)null), (impact.Risk, impact.Score));
        Assert.Empty(impact.Reasons);
    }
}
