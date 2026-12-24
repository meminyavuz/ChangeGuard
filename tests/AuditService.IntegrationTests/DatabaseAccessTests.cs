using Npgsql;

namespace ChangeGuard.AuditService.IntegrationTests;

public class DatabaseAccessTests(AuditApiFactory factory) : IClassFixture<AuditApiFactory>
{
    private const string Insert =
        """
        INSERT INTO "AuditEntries" ("Id", "Type", "ActorName", "OccurredAt", "Details")
        VALUES (gen_random_uuid(), 'test', 'system', now(), '{}')
        """;

    private async Task AssertDenied(string sql)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => factory.Database.ExecuteAsServiceAsync(sql));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task Service_can_add_entries() => await factory.Database.ExecuteAsServiceAsync(Insert);

    [Theory]
    [InlineData("""UPDATE "AuditEntries" SET "ActorName" = 'someone else' """)]
    [InlineData("""DELETE FROM "AuditEntries" """)]
    [InlineData("""TRUNCATE "AuditEntries" """)]
    [InlineData("""DROP TABLE "AuditEntries" """)]
    [InlineData("""DELETE FROM "__EFMigrationsHistory" """)]
    [InlineData("CREATE TABLE new_table (id int)")]
    [InlineData("CREATE TEMPORARY TABLE new_table (id int)")]
    [InlineData("CREATE ROLE new_role SUPERUSER")]
    public Task Service_cannot_change_entries_tables_or_roles(string sql) => AssertDenied(sql);

    [Fact]
    public async Task Service_cannot_give_itself_more_privileges()
    {
        // PostgreSQL answers with a warning instead of an error, but grants nothing.
        await factory.Database.ExecuteAsServiceAsync("""GRANT DELETE ON "AuditEntries" TO test_service""");

        await AssertDenied("""DELETE FROM "AuditEntries" """);
    }

    [Fact]
    public async Task Role_of_another_service_cannot_connect()
    {
        await factory.Database.ExecuteAsAdminAsync("CREATE ROLE other_service LOGIN PASSWORD 'other'");
        var connection = new NpgsqlConnectionStringBuilder(factory.Database.AdminConnectionString)
        {
            Username = "other_service",
            Password = "other"
        };

        await using var other = new NpgsqlConnection(connection.ConnectionString);
        var error = await Assert.ThrowsAsync<PostgresException>(() => other.OpenAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }
}
