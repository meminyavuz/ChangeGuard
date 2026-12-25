using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;

namespace ChangeGuard.ImpactService.IntegrationTests;

public class ImpactTests(ImpactApiFactory factory) : IClassFixture<ImpactApiFactory>
{
    private readonly FakeServices _others = factory.Others;
    private readonly HttpClient _client = factory.Identity.SignIn(factory.CreateClient());

    private record AffectedAsset(Guid Id, string Name, string Type, string OwnerTeam, int Level, Guid[] Uses);
    private record MissingAsset(Guid Id, string Name, string Type);
    private record ImpactResponse(
        string Risk, int AffectedAssetCount, int AffectedTeamCount,
        AffectedAsset[] AffectedAssets, MissingAsset[] MissingAssets);

    private static string Url(Guid id) => $"/api/change-requests/{id}/impact";

    private async Task<ImpactResponse> Analyze(params Guid[] assetIds) =>
        (await _client.GetFromJsonAsync<ImpactResponse>(Url(_others.AddChangeRequest(assetIds))))!;

    private static (string, int)[] Levels(ImpactResponse impact) =>
        impact.AffectedAssets.Select(a => (a.Name, a.Level)).ToArray();

    [Fact]
    public async Task Direct_and_indirect_users_are_returned_with_their_level()
    {
        var customers = _others.AddAsset("Customers");
        var billing = _others.AddAsset("Billing", "Finance", customers);
        _others.AddAsset("Api", "Sales", customers);
        var report = _others.AddAsset("Report", "Finance", billing);

        var impact = await Analyze(customers);

        Assert.Equal([("Api", 1), ("Billing", 1), ("Report", 2)], Levels(impact));
        Assert.Equal(
            new AffectedAsset(report, "Report", "Service", "Finance", 2, []), impact.AffectedAssets[^1] with { Uses = [] });
        Assert.Equal(("High", 3, 2), (impact.Risk, impact.AffectedAssetCount, impact.AffectedTeamCount));
        Assert.Empty(impact.MissingAssets);
    }

    [Fact]
    public async Task Cycles_end_and_selected_assets_are_not_affected()
    {
        var a = _others.AddAsset("cycle.a");
        var b = _others.AddAsset("cycle.b", uses: a);
        var c = _others.AddAsset("cycle.c", uses: b);
        _others.AddDependency(a, c);

        Assert.Equal([("cycle.b", 1), ("cycle.c", 2)], Levels(await Analyze(a)));
        Assert.Equal([("cycle.c", 1)], Levels(await Analyze(a, b)));
    }

    [Fact]
    public async Task Asset_reached_twice_is_listed_once_at_its_nearest_level()
    {
        var table = _others.AddAsset("near.table");
        var service = _others.AddAsset("near.service", uses: table);
        _others.AddAsset("near.report", uses: [service, table]);

        Assert.Equal([("near.report", 1), ("near.service", 1)], Levels(await Analyze(table)));
    }

    [Fact]
    public async Task Levels_larger_than_the_catalog_limit_are_split()
    {
        var table = _others.AddAsset("large.table");
        for (var i = 0; i < 1001; i++)
        {
            var user = _others.AddAsset($"large.{i:0000}", uses: table);
            if (i == 1000)
            {
                _others.AddAsset("large.second-level", uses: user);
            }
        }

        var impact = await Analyze(table);

        Assert.Equal(1002, impact.AffectedAssetCount);
        Assert.Equal(("large.second-level", 2), Levels(impact)[^1]);
    }

    [Theory]
    [InlineData(0, 0, "Low")]
    [InlineData(1, 0, "Medium")]
    [InlineData(3, 0, "Medium")]
    [InlineData(4, 0, "High")]
    [InlineData(6, 0, "High")]
    [InlineData(1, 1, "High")]
    public async Task Risk_depends_on_affected_assets_and_teams(int sales, int finance, string risk)
    {
        var table = _others.AddAsset("risk.table", "Operations");
        for (var i = 0; i < sales; i++)
        {
            _others.AddAsset($"risk.sales{i}", i % 2 == 0 ? "Sales" : "SALES", table);
        }

        for (var i = 0; i < finance; i++)
        {
            _others.AddAsset($"risk.finance{i}", "Finance", table);
        }

        Assert.Equal(risk, (await Analyze(table)).Risk);
    }

    [Theory]
    [InlineData(1, "Unknown")]
    [InlineData(6, "High")]
    public async Task Deleted_asset_makes_the_risk_unknown_unless_it_is_already_high(int affected, string risk)
    {
        var deleted = _others.AddAsset("deleted.table");
        var table = _others.AddAsset("deleted.other");
        for (var i = 0; i < affected; i++)
        {
            _others.AddAsset($"deleted.user{i}", uses: table);
        }

        var request = _others.AddChangeRequest(deleted, table);
        _others.DeleteAsset(deleted);
        var impact = (await _client.GetFromJsonAsync<ImpactResponse>(Url(request)))!;

        Assert.Equal(risk, impact.Risk);
        Assert.Equal([new MissingAsset(deleted, "deleted.table", "Service")], impact.MissingAssets);
        Assert.Equal(affected, impact.AffectedAssetCount);
    }

    [Fact]
    public async Task Every_affected_asset_tells_what_it_uses()
    {
        var table = _others.AddAsset("uses.table");
        var other = _others.AddAsset("uses.other");
        var a = _others.AddAsset("uses.a", uses: table);
        var b = _others.AddAsset("uses.b", uses: [table, a]);
        var c = _others.AddAsset("uses.c", uses: [a, b, other]);

        var uses = (await Analyze(table)).AffectedAssets.ToDictionary(x => x.Id, x => x.Uses.ToHashSet());

        Assert.Equal([table], uses[a]);
        Assert.Equal([table, a], uses[b]);
        // The other asset does not change, so it does not explain anything.
        Assert.Equal([a, b], uses[c]);
    }

    [Fact]
    public async Task Impact_of_an_asset_is_shown_without_a_change_request()
    {
        var table = _others.AddAsset("preview.table");
        var service = _others.AddAsset("preview.service", "Finance", table);
        _others.AddAsset("preview.report", "Sales", service);

        var impact = (await _client.GetFromJsonAsync<ImpactResponse>($"/api/assets/{table}/impact"))!;

        Assert.Equal([("preview.service", 1), ("preview.report", 2)], Levels(impact));
        Assert.Equal("High", impact.Risk);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/assets/{Guid.NewGuid()}/impact")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync($"/api/assets/{table}/impact")).StatusCode);
    }

    [Fact]
    public async Task Request_that_the_user_cannot_see_returns_not_found() =>
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(Url(Guid.NewGuid()))).StatusCode);

    [Fact]
    public async Task Missing_token_returns_unauthorized() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Url(Guid.NewGuid()))).StatusCode);

    [Fact]
    public async Task Token_of_the_user_is_sent_to_both_services()
    {
        var client = factory.Identity.SignIn(factory.CreateClient(), "forwarded@example.com");
        var request = _others.AddChangeRequest(_others.AddAsset("token.table"));

        (await client.GetAsync(Url(request))).EnsureSuccessStatusCode();

        var hosts = _others.Requests
            .Where(r => Equals(r.Headers.Authorization, client.DefaultRequestHeaders.Authorization))
            .Select(r => r.RequestUri!.Host);
        Assert.Equal(["change-requests.test", "catalog.test"], hosts);
    }

    public static TheoryData<string> Failures => ["refused", "error", "forbidden", "invalid"];

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Failing_service_returns_service_unavailable_instead_of_a_partial_result(string failure)
    {
        Task<HttpResponseMessage> Fail(CancellationToken _) => failure switch
        {
            "refused" => throw new HttpRequestException("Connection refused"),
            "error" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)),
            "forbidden" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)),
            _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not json") })
        };
        var table = _others.AddAsset("failing.table");
        var secondLevel = _others.AddAsset("failing.service", uses: table);
        _others.Break(secondLevel, Fail);
        var catalogFails = _others.AddChangeRequest(table);
        var requestFails = Guid.NewGuid();
        _others.Break(requestFails, Fail);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await _client.GetAsync(Url(catalogFails))).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await _client.GetAsync(Url(requestFails))).StatusCode);
    }

    [Fact]
    public async Task Analysis_that_takes_too_long_returns_service_unavailable()
    {
        using var impatient = factory.WithWebHostBuilder(builder => builder.UseSetting("Analysis:TimeoutSeconds", "1"));
        var client = factory.Identity.SignIn(impatient.CreateClient());
        var table = _others.AddAsset("slow.table");
        _others.Break(table, async cancellationToken =>
        {
            await Task.Delay(TimeSpan.FromSeconds(4), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { dependents = Array.Empty<object>(), missingAssetIds = Array.Empty<Guid>(), missingColumns = Array.Empty<object>() })
            };
        });

        var response = await client.GetAsync(Url(_others.AddChangeRequest(table)));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}
