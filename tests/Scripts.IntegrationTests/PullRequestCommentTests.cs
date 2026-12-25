using System.Text.Json;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Http;

namespace ChangeGuard.Scripts.IntegrationTests;

public class PullRequestCommentTests : IClassFixture<ScriptFixture>
{
    private const string Checks = "/api/impact-checks";
    private const string Comments = "/repos/team/shop/issues/7/comments";
    private const string OneComment = "/repos/team/shop/issues/comments/";
    private const string Token = "token-of-github";

    private static readonly Guid Customers = Guid.NewGuid();
    private static readonly Guid Orders = Guid.NewGuid();

    private readonly ScriptFixture _script;
    private readonly List<object> _comments = [];
    private readonly HashSet<string> _unknownTables = [];
    private readonly HashSet<string> _unknownColumns = [];
    private (string Risk, int? Score) _risk = ("Medium", 45);

    public PullRequestCommentTests(ScriptFixture script)
    {
        _script = script;
        _script.Requests.Clear();
        _script.Answer = Answer;
    }

    private IResult Answer(ReceivedRequest request)
    {
        if (request.Path == Checks)
        {
            return Results.Json(Check(request.Body!.Value));
        }

        if (request is { Method: "GET", Path: Comments })
        {
            var page = int.Parse(request.Query.Split("page=")[^1]);
            return Results.Json(_comments.Skip((page - 1) * 100).Take(100));
        }

        return request switch
        {
            { Method: "POST", Path: Comments } => Results.Json(new { id = 1 }, statusCode: 201),
            { Method: "PATCH" } when request.Path.StartsWith(OneComment) => Results.Json(new { id = 1 }),
            _ => Results.NotFound()
        };
    }

    private object Check(JsonElement question)
    {
        var tables = question.GetProperty("tables").EnumerateArray().ToArray();
        var known = tables.Where(t => !_unknownTables.Contains(NameOf(t))).ToArray();
        var missing = known
            .SelectMany(t => t.GetProperty("columns").EnumerateArray().Select(NameOf).Where(_unknownColumns.Contains))
            .Select(name => new { assetId = Customers, assetName = "shop.Customers", name })
            .ToArray();
        var isComplete = known.Length == tables.Length && missing.Length == 0;
        return new
        {
            tables = tables.Select(t => new
            {
                schema = t.GetProperty("schema").GetString(),
                name = NameOf(t),
                assets = known.Contains(t) ? new[] { new { id = Customers, name = "shop.Customers", type = "Table", ownerTeam = "Sales" } } : []
            }),
            impact = new
            {
                risk = isComplete ? _risk.Risk : "Unknown",
                score = isComplete ? _risk.Score : null,
                reasons = isComplete
                    ? new object[] { new { kind = "AffectedTeams", count = 2, points = 30 }, new { kind = "ColumnRemoved", count = (int?)null, points = 15 } }
                    : [],
                affectedAssetCount = 3,
                affectedTeamCount = 2,
                affectedAssets = new object[]
                {
                    Affected(Orders, "Order `service`\n@everyone", "Satış", 1, Customers,
                        new { assetId = Customers, columns = new[] { new { name = "Email", lastSeenAt = "2026-12-22T08:00:00+00:00" } }, unknown = true }),
                    Affected(Guid.NewGuid(), "Reader", "Finance", 1, Customers,
                        new { assetId = Customers, columns = Array.Empty<object>(), unknown = true }),
                    Affected(Guid.NewGuid(), "Shop", "Web", 2, Orders)
                },
                missingAssets = Array.Empty<object>(),
                missingColumns = missing
            }
        };
    }

    private static object Affected(Guid id, string name, string ownerTeam, int level, Guid uses, params object[] columnUsages) =>
        new { id, name, type = "Service", ownerTeam, level, uses = new[] { uses }, columnUsages };

    private static string NameOf(JsonElement element) => element.GetProperty("name").GetString()!;

    private static object Comment(int id, string? body, string login = "github-actions[bot]") => new { id, body, user = new { login } };

    private async Task<ExecResult> Run(string sql, bool isPrivate = true, params string[] settings)
    {
        await _script.WriteFileAsync("/work/change 1.sql", sql);
        return await RunFiles(["change 1.sql"], isPrivate, settings);
    }

    private async Task<ExecResult> RunFiles(string[] files, bool isPrivate = true, params string[] settings)
    {
        await _script.WriteFileAsync("/work/event.json", JsonSerializer.Serialize(new
        {
            pull_request = new { number = 7, head = new { sha = "abcdef1234567890" } },
            repository = new Dictionary<string, object> { ["full_name"] = "team/shop", ["private"] = isPrivate }
        }));
        return await _script.RunWithAsync(
            ["CHANGEGUARD_ALLOW_HTTP=true", $"GITHUB_TOKEN={Token}", "GITHUB_EVENT_PATH=/work/event.json", .. settings],
            ["comment", "shop", .. files]);
    }

    private ReceivedRequest? Written => _script.Requests.SingleOrDefault(r => r.Method is "PATCH" || r is { Method: "POST", Path: Comments });

    private string Text => Written!.Body!.Value.GetProperty("body").GetString()!;

    private async Task<string> CommentFor(string sql, bool isPrivate = true, params string[] settings)
    {
        _script.Requests.Clear();
        var result = await Run(sql, isPrivate, settings);
        Assert.True(result.ExitCode == 0, result.Stderr);
        return Text;
    }

    /// <summary>What the script asked last.</summary>
    private async Task<string[]> Changes(string sql)
    {
        _script.Requests.Clear();
        var result = await Run(sql);
        Assert.True(result.ExitCode == 0, result.Stderr);
        var question = _script.Requests.LastOrDefault(r => r.Path == Checks)?.Body;
        return question is null ? [] : ScriptFixture.Describe(question.Value);
    }

    [Fact]
    public async Task Comment_explains_what_the_change_affects()
    {
        var text = await CommentFor("""ALTER TABLE "Customers" DROP COLUMN "Fax", RENAME COLUMN "Email" TO "Mail";""");

        Assert.Equal(("POST", $"Bearer {Token}"), (Written!.Method, Written.Authorization));
        Assert.Equal("Bearer token-of-client-1", _script.Requests.Single(r => r.Path == Checks).Authorization);
        Assert.StartsWith("<!-- changeguard:", text);
        Assert.Contains("ChangeGuard: 45/100, orta risk", text);
        Assert.Contains("- `Customers`: `Fax` siliniyor, `Email` → `Mail`", text);
        Assert.Contains("3 varlık ve 2 ekip etkileniyor", text);
        // Names cannot notify people or format the comment.
        Assert.Contains("- `Order service @everyone` (`Satış`): `Email` (son görülme 22.12.2026) kolonunu kullanıyor, başka hangi kolonları kullandığı belirsiz", text);
        Assert.Contains("- `Reader` (`Finance`): hangi kolonları kullandığı belirsiz", text);
        Assert.Contains("- `Shop` (`Web`): `Order service @everyone` üzerinden", text);
        Assert.Contains("- 2 ekip etkileniyor: 30 puan", text);
        Assert.Contains("Bir onay yeterli.", text);
        Assert.Contains("/change-requests/new)", text);
        Assert.Contains("abcdef1 için", text);
    }

    [Fact]
    public async Task Names_stay_out_of_a_public_repository_unless_they_are_allowed()
    {
        const string sql = "ALTER TABLE customers DROP COLUMN fax;";
        _script.Requests.Clear();
        var result = await Run(sql, isPrivate: false);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("45/100", Text);
        Assert.Contains("3 varlık ve 2 ekip etkileniyor", Text);
        foreach (var name in new[] { "Order", "Reader", "Satış", "Finance", "shop.Customers", "host.testcontainers" })
        {
            Assert.DoesNotContain(name, Text + result.Stdout + result.Stderr);
        }

        Assert.Contains("Reader", await CommentFor(sql, false, "CHANGEGUARD_SHOW_NAMES=true"));
    }

    [Fact]
    public async Task Earlier_comment_is_updated_also_when_nothing_is_left()
    {
        var marker = (await CommentFor("DROP TABLE customers;")).Split('\n')[0];
        // Somebody else can write the marker, and a comment can be without text.
        _comments.AddRange(Enumerable.Range(1, 99).Select(i => Comment(i, "text")));
        _comments.AddRange([Comment(100, marker, "somebody"), Comment(101, null), Comment(102, $"{marker}\nold"), Comment(103, marker)]);

        await CommentFor("DROP TABLE customers;");
        Assert.Equal(("PATCH", $"{OneComment}102"), (Written!.Method, Written.Path));

        var text = await CommentFor("CREATE TABLE other (id int);");
        Assert.Equal(("PATCH", $"{OneComment}102"), (Written!.Method, Written.Path));
        Assert.Contains("değiştiren bir komut yok", text);
        Assert.DoesNotContain("onay", text);

        _script.Requests.Clear();
        Assert.Equal(0, (await RunFiles([])).ExitCode);
        Assert.Equal("PATCH", Written!.Method);
    }

    [Fact]
    public async Task Nothing_is_written_and_nothing_asked_without_a_relevant_change()
    {
        var result = await Run("ALTER TABLE customers ADD COLUMN fax text; INSERT INTO customers VALUES ('DROP TABLE x;');");

        Assert.True(result.ExitCode == 0, result.Stderr);
        Assert.Equal(["GET"], _script.Requests.Select(r => r.Method));
    }

    [Theory]
    [InlineData("DO $$ BEGIN EXECUTE 'ALTER TABLE a DROP COLUMN secret'; END $$;", "execute '…'")]
    [InlineData("ALTER TABLE [dbo].[a] DROP COLUMN b;", "alter table [ dbo ]")]
    [InlineData("ALTER TABLE a FROBNICATE b;", "alter table a frobnicate b")]
    [InlineData("DROP SCHEMA billing CASCADE;", "drop schema billing cascade")]
    public async Task Command_that_cannot_be_read_is_shown_and_makes_the_risk_unknown(string sql, string shown)
    {
        var text = await CommentFor(sql + " ALTER TABLE customers DROP COLUMN fax;");

        Assert.Contains($"`change 1.sql`: `{shown}", text);
        Assert.Contains("ChangeGuard: risk bilinmiyor", text);
        Assert.DoesNotContain("/100", text);
        Assert.DoesNotContain("secret", text);
        Assert.Contains("İki onay gerekir.", text);

        _risk = ("High", 80);
        Assert.Contains("ChangeGuard: yüksek risk", await CommentFor(sql + " DROP TABLE customers;"));
        Assert.Contains("risk bilinmiyor", await CommentFor(sql));
    }

    [Fact]
    public async Task What_the_files_create_themselves_is_not_missing()
    {
        _unknownTables.UnionWith(["fresh", "renamed"]);
        _unknownColumns.UnionWith(["added", "mail"]);

        Assert.Equal(["customers: Rename email"], await Changes(
            """
            CREATE TABLE IF NOT EXISTS public.fresh (id int, old int);
            ALTER TABLE fresh DROP COLUMN old;
            ALTER TABLE customers ADD added int, RENAME email TO mail;
            ALTER TABLE customers DROP COLUMN added, RENAME mail TO email;
            """));
        Assert.Contains("45/100", Text);
        Assert.DoesNotContain("fresh", Text);

        // The catalog knows it, so it existed before.
        Assert.Equal(["known"], await Changes("CREATE TABLE known (id int); DROP TABLE known;"));

        _script.Requests.Clear();
        Assert.Equal(0, (await Run("CREATE TABLE fresh (id int); DROP TABLE fresh;")).ExitCode);
        Assert.Null(Written);
    }

    [Fact]
    public async Task Tables_and_columns_that_the_catalog_does_not_know_are_shown()
    {
        _unknownTables.Add("ghost");
        _unknownColumns.Add("lost");

        var text = await CommentFor("DROP TABLE ghost; ALTER TABLE customers DROP COLUMN lost;");

        Assert.Contains("ChangeGuard: risk bilinmiyor", text);
        Assert.Contains("Katalogda bulunamayan tablolar**, kimin kullandığı bilinmiyor: `ghost`", text);
        Assert.Contains("`shop.Customers` içinde `lost`", text);
        Assert.DoesNotContain("shop.Customers", await CommentFor("ALTER TABLE customers DROP COLUMN lost;", isPrivate: false));
    }

    [Fact]
    public async Task All_files_are_read_and_files_that_are_not_text_are_shown()
    {
        await _script.WriteFileAsync("/work/a.sql", "\uFEFFDROP TABLE a;");
        await _script.WriteFileAsync("/work/b.sql", "D\0R\0O\0P\0");
        await _script.WriteFileAsync("/work/empty.sql", "");

        var result = await RunFiles(["a.sql", "b.sql", "empty.sql"]);

        Assert.True(result.ExitCode == 0, result.Stderr);
        Assert.Contains("- `a`: siliniyor", Text);
        Assert.Contains("`b.sql`: `(UTF-8 değil)`", Text);
    }

    [Fact]
    public async Task Nothing_is_written_when_the_impact_is_not_known()
    {
        var answers = _script.Answer;
        foreach (var (answer, message) in new (IResult, string)[]
                 {
                     (Results.Problem(statusCode: 403, detail: "Not allowed."), "403"), (Results.Text("<html>"), "not readable")
                 })
        {
            _script.Requests.Clear();
            _script.Answer = r => r.Path == Checks ? answer : answers(r);

            var result = await Run("DROP TABLE a;");

            Assert.Equal(1, result.ExitCode);
            Assert.Contains(message, result.Stderr);
            Assert.Null(Written);
        }
    }

    [Fact]
    public async Task Refused_comment_fails_and_no_secret_is_shown()
    {
        var answers = _script.Answer;
        _script.Answer = r => r is { Method: "POST", Path: Comments }
            ? Results.Json(new { message = "Resource not accessible" }, statusCode: 403) : answers(r);

        var result = await Run("DROP TABLE a;");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Resource not accessible", result.Stderr);
        Assert.DoesNotContain("token-of", result.Stdout + result.Stderr);
        Assert.DoesNotContain(ScriptFixture.Secret, result.Stdout + result.Stderr);
    }

    [Theory]
    [InlineData("GITHUB_TOKEN=", "GITHUB_TOKEN")]
    [InlineData("GITHUB_EVENT_PATH=", "pull requests")]
    [InlineData("CHANGEGUARD_CLIENT_SECRET=", "CHANGEGUARD_CLIENT_SECRET")]
    public async Task Missing_setting_is_named(string setting, string message)
    {
        var result = await Run("DROP TABLE a;", settings: setting);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(message, result.Stderr);
        Assert.Empty(_script.Requests);
    }

    [Fact]
    public async Task File_that_does_not_exist_fails()
    {
        var result = await RunFiles(["nothing.sql"]);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("nothing.sql", result.Stderr);
        Assert.Empty(_script.Requests);
    }
}
