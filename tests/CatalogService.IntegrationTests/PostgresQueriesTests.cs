using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Npgsql;
using Testcontainers.PostgreSql;

namespace ChangeGuard.CatalogService.IntegrationTests;

/// <summary>Runs the SQL file that teams get, after some services used a real database.</summary>
public sealed class PostgresQueriesTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18")
        .WithCommand("-c", "shared_preload_libraries=pg_stat_statements")
        .Build();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        await RunAsync(null,
            """
            CREATE EXTENSION pg_stat_statements;
            CREATE SCHEMA billing;
            CREATE TABLE "Customers" ("Id" int, "Email" text, "Fax" text, "Şehir" text, price int);
            CREATE TABLE billing.orders (id int, customer int, total int);
            CREATE TABLE log (at date, message text) PARTITION BY RANGE (at);
            CREATE TABLE log_2026 PARTITION OF log FOR VALUES FROM ('2026-01-01') TO ('2027-01-01');
            CREATE VIEW emails AS SELECT "Email" FROM "Customers";
            CREATE ROLE app LOGIN PASSWORD 'app' IN ROLE pg_read_all_data, pg_write_all_data;
            CREATE ROLE watcher LOGIN PASSWORD 'watcher' IN ROLE pg_read_all_stats;
            CREATE ROLE stranger LOGIN PASSWORD 'stranger';
            GRANT CREATE ON SCHEMA public TO app;
            """);
    }

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    private async Task<object?> RunAsync(string? user, string sql)
    {
        var address = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Pooling = false };
        if (user is not null)
        {
            (address.Username, address.Password) = (user, user);
        }

        await using var connection = new NpgsqlConnection(address.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    private static string Script => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "postgres-queries.sql"));

    private async Task<JsonNode> ReadAsync(string user = "watcher") =>
        JsonNode.Parse((string)(await RunAsync(user, Script))!)!;

    /// <summary>What the file says after a service ran only this query, for example "Customers: Id, Email ?".</summary>
    private async Task<string> SeenAsync(string query)
    {
        await RunAsync(null, "SELECT pg_stat_statements_reset()");
        await RunAsync("app", query);
        return string.Join("; ", (await ReadAsync())["usages"]!.AsArray()
            .Where(u => (string?)u!["user"] == "app")
            .Select(u => $"{u!["name"]}: {string.Join(", ", u["columns"]!.AsArray())}{((bool)u["unknown"]! ? " ?" : "")}"));
    }

    [Fact]
    public async Task Columns_are_found_and_unnamed_ones_are_unknown()
    {
        (string Query, string Expected)[] cases =
        [
            ("""SELECT c."Id", c."Email" FROM "Customers" AS c WHERE c."Şehir" = 'x'""", "Customers: Email, Id, Şehir"),
            // Names without quotes are small letters, so this is another word than the column "Fax".
            ("""SELECT count(*)::int, 1 AS Fax FROM "Customers" WHERE "Id" * 2 > 3""", "Customers: Id"),
            ("""SELECT price*2, price * price FROM "Customers" """, "Customers: price"),
            ("""UPDATE "Customers" SET "Fax" = NULL WHERE "Id" = 1""", "Customers: Fax, Id"),
            ("""INSERT INTO "Customers" ("Id", "Email") VALUES (1, 'a')""", "Customers: Email, Id"),
            ("SELECT o.total FROM billing.orders o JOIN \"Customers\" c ON c.\"Id\" = o.customer", "orders: customer, total; Customers: Id"),
            ("SELECT \"Email\" FROM emails", "emails: Email"),
            ("SELECT message FROM log_2026", "log: message"),
            // A quote in a comment or a text must not hide the rest.
            ("/* it's \" */ SELECT \"Id\" -- don't \"\nFROM \"Customers\" WHERE \"Email\" <> 'a\"b'", "Customers: Email, Id"),
            ("""SELECT * FROM "Customers" """, "Customers:  ?"),
            ("""SELECT c.*, 1 FROM "Customers" c""", "Customers:  ?"),
            ("""SELECT "Id", * FROM "Customers" """, "Customers: Id ?"),
            ("""SELECT DISTINCT ON ("Id") * FROM "Customers" """, "Customers: Id ?"),
            ("""UPDATE "Customers" SET "Fax" = '1' RETURNING *""", "Customers: Fax ?"),
            ("""SELECT row_to_json(c) FROM "Customers" c""", "Customers:  ?"),
            ("""INSERT INTO "Customers" VALUES (1, 'a', 'b', 'c', 1)""", "Customers:  ?"),
            ("""INSERT INTO public."Customers" SELECT 1, 'a'""", "Customers:  ?"),
            ("""TABLE "Customers" """, "Customers:  ?")
        ];

        foreach (var (query, expected) in cases)
        {
            Assert.Equal((query, expected), (query, await SeenAsync(query)));
        }

        // Changing the structure is not using it.
        await RunAsync(null, "ALTER TABLE \"Customers\" OWNER TO app");
        Assert.Equal("", await SeenAsync("CREATE INDEX ON \"Customers\" (\"Fax\")"));
        Assert.Equal("", await SeenAsync("ALTER TABLE \"Customers\" ADD \"New\" text"));
    }

    [Fact]
    public async Task File_can_be_imported_and_contains_no_query()
    {
        await RunAsync("app", "SELECT \"Email\" FROM \"Customers\" WHERE \"Fax\" = 'secret-value'");
        var file = await ReadAsync();

        Assert.DoesNotContain("secret-value", file.ToJsonString());
        Assert.DoesNotContain("SELECT", file.ToJsonString());
        Assert.Equal(0, (long)file["hiddenQueries"]!);
        Assert.Equal(0, (long)file["evictions"]!);
        Assert.True((DateTimeOffset)file["since"]! < (DateTimeOffset)file["takenAt"]!);

        var factory = new CatalogApiFactory();
        await factory.InitializeAsync();
        try
        {
            var response = await factory.CreateClientAs("Admin").PostAsync(
                "/api/usage-imports/preview", new StringContent(file.ToJsonString(), Encoding.UTF8, "application/json"));
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            Assert.Contains(
                "public.Customers", (await response.Content.ReadFromJsonAsync<JsonNode>())!["missingTables"]!.AsArray().Select(t => (string?)t));
        }
        finally
        {
            await ((IAsyncLifetime)factory).DisposeAsync();
        }
    }

    [Fact]
    public async Task User_without_the_right_learns_that_queries_are_hidden()
    {
        await RunAsync("app", "SELECT \"Email\" FROM \"Customers\"");

        Assert.True((long)(await ReadAsync("stranger"))["hiddenQueries"]! > 0);
    }
}
