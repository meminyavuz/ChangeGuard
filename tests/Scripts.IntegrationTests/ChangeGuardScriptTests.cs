using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Http;

namespace ChangeGuard.Scripts.IntegrationTests;

public class ChangeGuardScriptTests : IClassFixture<ScriptFixture>
{
    private const string RequestId = "0197a1b2-0000-7000-8000-000000000001";

    private const string Catalog =
        """
        [
          { "name": "Stok servisi", "type": "Service", "ownerTeam": "Depo",
            "uses": [ { "type": "Table", "name": "Müşteri \"A\" tablosu" } ] },
          { "name": "Müşteri \"A\" tablosu", "type": "Table", "ownerTeam": "Depo", "uses": [] }
        ]
        """;

    private readonly ScriptFixture _script;

    public ChangeGuardScriptTests(ScriptFixture script)
    {
        _script = script;
        _script.Requests.Clear();
    }

    private ReceivedRequest[] Syncs => [.. _script.Requests.Where(r => r.Path == "/api/catalog-sync")];

    private static IResult Synced(params object[] missing) =>
        Results.Json(new { assetId = Guid.NewGuid(), added = 1, removed = 0, missing });

    private static string NameIn(ReceivedRequest request) => request.Body!.Value.GetProperty("name").GetString()!;

    private static void AssertFailed(ExecResult result, string message)
    {
        Assert.Equal(1, result.ExitCode);
        Assert.Contains(message, result.Stderr);
    }

    [Fact]
    public async Task Sync_sends_every_asset_with_the_token_of_the_client()
    {
        _script.Answer = _ => Synced();
        await _script.WriteFileAsync("/work/changeguard.json", Catalog);

        var result = await _script.RunAsync("sync");

        Assert.True(result.ExitCode == 0, result.Stderr);
        Assert.Equal(["Stok servisi", "Müşteri \"A\" tablosu"], Syncs.Select(NameIn));
        Assert.All(Syncs, r => Assert.Equal(("PUT", "Bearer token-of-client-1"), (r.Method, r.Authorization)));
        Assert.Equal(
            "Müşteri \"A\" tablosu", Syncs[0].Body!.Value.GetProperty("uses")[0].GetProperty("name").GetString());
        Assert.DoesNotContain(ScriptFixture.Secret, result.Stdout + result.Stderr);
        Assert.DoesNotContain("token-of", result.Stdout + result.Stderr);
    }

    [Fact]
    public async Task Sync_repeats_an_asset_that_uses_a_later_one_in_the_file()
    {
        _script.Answer = r => NameIn(r) == "Stok servisi" && Syncs.Length == 1
            ? Synced(new { type = "Table", name = "Müşteri \"A\" tablosu" })
            : Synced();
        await _script.WriteFileAsync("/work/changeguard.json", Catalog);

        var result = await _script.RunAsync("sync");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["Stok servisi", "Müşteri \"A\" tablosu", "Stok servisi"], Syncs.Select(NameIn));
        Assert.DoesNotContain("not in the catalog", result.Stdout + result.Stderr);
    }

    [Fact]
    public async Task Sync_only_warns_about_missing_assets()
    {
        _script.Answer = _ => Synced(new { type = "Service", name = "Ödeme" });
        await _script.WriteFileAsync(
            "/work/other.json", """[{ "name": "A", "type": "Service", "ownerTeam": "B", "uses": [] }]""");

        var result = await _script.RunAsync("sync", "other.json");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Service \"Ödeme\" is not in the catalog", result.Stderr);
    }

    [Fact]
    public async Task Sync_fails_when_an_asset_is_refused_but_sends_the_others()
    {
        _script.Answer = r => NameIn(r) == "Stok servisi"
            ? Results.Problem(statusCode: 409, detail: "Not managed by this client.")
            : Synced();
        await _script.WriteFileAsync("/work/changeguard.json", Catalog);

        var result = await _script.RunAsync("sync");

        AssertFailed(result, "Not managed by this client.");
        Assert.Contains("409", result.Stderr);
        Assert.Equal(2, Syncs.Length);
    }

    [Theory]
    [InlineData("[{ \"name\": ")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("[1]")]
    public async Task Sync_fails_when_the_file_is_not_a_list_of_assets(string content)
    {
        await _script.WriteFileAsync("/work/invalid.json", content);

        AssertFailed(await _script.RunAsync("sync", "invalid.json"), "invalid.json");
        Assert.Empty(_script.Requests);
    }

    [Fact]
    public async Task Sync_fails_when_the_file_does_not_exist() =>
        AssertFailed(await _script.RunAsync("sync", "nothing.json"), "nothing.json");

    [Fact]
    public async Task Check_succeeds_only_for_an_approved_request()
    {
        _script.Answer = _ => Results.Json(new { status = "Approved" });

        var result = await _script.RunAsync("check", RequestId);

        Assert.True(result.ExitCode == 0, result.Stderr);
        var request = _script.Requests.Last();
        Assert.Equal(
            ("GET", $"/api/change-requests/{RequestId}/approval/status", "Bearer token-of-client-1"),
            (request.Method, request.Path, request.Authorization));
    }

    [Theory]
    [InlineData("NotStarted")]
    [InlineData("Pending")]
    [InlineData("Rejected")]
    [InlineData("Cancelled")]
    [InlineData("NotApproved")]
    public async Task Check_fails_for_every_other_status(string status)
    {
        _script.Answer = _ => Results.Json(new { status });

        AssertFailed(await _script.RunAsync("check", RequestId), status);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(503)]
    public async Task Check_fails_when_the_answer_is_an_error(int statusCode)
    {
        // The body must not matter then.
        _script.Answer = _ => Results.Json(new { status = "Approved" }, statusCode: statusCode);

        AssertFailed(await _script.RunAsync("check", RequestId), statusCode.ToString());
    }

    [Fact]
    public async Task Check_fails_when_the_answer_is_not_json()
    {
        _script.Answer = _ => Results.Text("<html>Approved</html>");

        AssertFailed(await _script.RunAsync("check", RequestId), "not approved");
    }

    [Fact]
    public async Task Short_outage_is_retried()
    {
        var calls = 0;
        _script.Answer = _ => ++calls == 1 ? Results.StatusCode(503) : Results.Json(new { status = "Approved" });

        Assert.Equal(0, (await _script.RunAsync("check", RequestId)).ExitCode);
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData(RequestId + "/../x")]
    [InlineData(RequestId + "\nx")]
    public async Task Check_needs_the_id_of_a_change_request(string id)
    {
        AssertFailed(await _script.RunAsync("check", id), "id of a change request");
        Assert.Empty(_script.Requests);
    }

    [Fact]
    public async Task Wrong_secret_fails()
    {
        var result = await _script.RunWithAsync(
            ["CHANGEGUARD_ALLOW_HTTP=true", "CHANGEGUARD_CLIENT_SECRET=wrong-secret"], "check", RequestId);

        AssertFailed(result, "401");
        Assert.DoesNotContain("wrong-secret", result.Stdout + result.Stderr);
        Assert.Single(_script.Requests);
    }

    [Fact]
    public async Task Unreachable_server_fails() =>
        AssertFailed(
            await _script.RunWithAsync(
                ["CHANGEGUARD_ALLOW_HTTP=true", "CHANGEGUARD_URL=http://127.0.0.1:1"], "check", RequestId),
            "Could not reach");

    [Fact]
    public async Task Secret_is_not_sent_without_encryption()
    {
        AssertFailed(await _script.RunWithAsync([], "check", RequestId), "https");
        Assert.Empty(_script.Requests);
    }

    [Theory]
    [InlineData("CHANGEGUARD_URL")]
    [InlineData("CHANGEGUARD_CLIENT_ID")]
    [InlineData("CHANGEGUARD_CLIENT_SECRET")]
    public async Task Missing_setting_is_named(string name) =>
        AssertFailed(await _script.RunWithAsync(["CHANGEGUARD_ALLOW_HTTP=true", $"{name}="], "check", RequestId), name);

    [Fact]
    public async Task Unknown_command_shows_the_usage() =>
        AssertFailed(await _script.RunAsync("deploy"), "Usage");
}
