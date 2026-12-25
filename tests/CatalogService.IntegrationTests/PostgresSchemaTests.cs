using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Npgsql;

namespace ChangeGuard.CatalogService.IntegrationTests;

/// <summary>Runs the SQL file that teams get against a real database, and imports what it writes.</summary>
public class PostgresSchemaTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private const string Shop =
        """
        CREATE SCHEMA billing;
        CREATE TABLE "Customers" ("Id" int PRIMARY KEY, "Email" varchar(200) NOT NULL, "Fax" text, "Old" text, "Şehir" text);
        ALTER TABLE "Customers" DROP COLUMN "Old";
        CREATE TABLE billing.orders (
            id int PRIMARY KEY, customer int REFERENCES "Customers", parent int REFERENCES billing.orders);
        CREATE VIEW emails AS SELECT "Email" FROM "Customers" WHERE "Şehir" IS NOT NULL;
        CREATE MATERIALIZED VIEW summary AS SELECT count(*) AS total FROM billing.orders;
        CREATE VIEW everything AS SELECT c."Id", row_to_json(c) AS data FROM "Customers" c;
        CREATE TABLE log (at date) PARTITION BY RANGE (at);
        CREATE TABLE log_2026 PARTITION OF log FOR VALUES FROM ('2026-01-01') TO ('2027-01-01');
        CREATE VIEW recent AS SELECT at FROM log_2026;
        CREATE ROLE powerless LOGIN PASSWORD 'powerless';
        """;

    private static async Task<object?> RunAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    private async Task<string> ReadSchemaAsync(string database, string? setup)
    {
        await RunAsync(factory.Database.AdminConnectionString, $"CREATE DATABASE {database}");
        var address = new NpgsqlConnectionStringBuilder(factory.Database.AdminConnectionString) { Database = database };
        if (setup is not null)
        {
            await RunAsync(address.ConnectionString, setup);
            // The names are visible without any right on the tables.
            (address.Username, address.Password) = ("powerless", "powerless");
        }

        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "postgres-schema.sql"));
        return (string)(await RunAsync(address.ConnectionString, sql))!;
    }

    [Fact]
    public async Task File_describes_tables_views_and_what_they_use()
    {
        var schema = JsonNode.Parse(await ReadSchemaAsync("shop", Shop))!;

        Assert.Equal("shop", (string?)schema["database"]);
        Assert.Equal(
            [
                "Table billing.orders: id integer, customer integer, parent integer",
                "Table public.Customers: Id integer, Email character varying(200), Fax text, Şehir text",
                "View public.emails: Email character varying(200)",
                "View public.everything: Id integer, data json",
                "Table public.log: at date",
                "View public.recent: at date",
                "View public.summary: total bigint"
            ],
            schema["relations"]!.AsArray()
                .Select(r => $"{r!["type"]} {r["schema"]}.{r["name"]}: "
                    + string.Join(", ", r["columns"]!.AsArray().Select(c => $"{c!["name"]} {c["dataType"]}")))
                .Order(StringComparer.Ordinal).OrderBy(r => r[(r.IndexOf(' ') + 1)..], StringComparer.Ordinal));
        // Nobody can say which columns matter when a view counts rows or reads them whole.
        Assert.Equal(
            [
                "orders -> Customers: Id",
                "emails -> Customers: Email, Şehir",
                "everything -> Customers: ?",
                "recent -> log: at",
                "summary -> orders: ?"
            ],
            schema["usages"]!.AsArray().Select(u => $"{u!["name"]} -> {u["usesName"]}: "
                + (u["columns"] is { } columns ? string.Join(", ", columns.AsArray()) : "?")));

        foreach (var relation in schema["relations"]!.AsArray())
        {
            relation!["ownerTeam"] = "Sales";
        }

        var response = await factory.CreateClientAs("Admin").PostAsync(
            "/api/schema-imports", new StringContent(schema.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Equal(7, (await response.Content.ReadFromJsonAsync<JsonNode>())!["created"]!.AsArray().Count);
    }

    [Fact]
    public async Task Empty_database_gives_an_empty_list()
    {
        var schema = JsonNode.Parse(await ReadSchemaAsync("nothing", setup: null))!;

        Assert.Empty(schema["relations"]!.AsArray());
        Assert.Empty(schema["usages"]!.AsArray());
    }
}
