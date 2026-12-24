using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace ChangeGuard.Testing;

/// <summary>
/// A real PostgreSQL. The admin creates the tables, and the service under test connects
/// with the same limited privileges as outside the tests.
/// </summary>
public sealed class TestDatabase(string privileges = "SELECT, INSERT, UPDATE, DELETE") : IAsyncDisposable
{
    private const string ServiceRole = "test_service";
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18").Build();

    public string AdminConnectionString => _container.GetConnectionString();

    public string ServiceConnectionString =>
        new NpgsqlConnectionStringBuilder(AdminConnectionString)
        {
            Username = ServiceRole,
            Password = ServiceRole
        }.ConnectionString;

    public async Task StartAsync<TDbContext>()
        where TDbContext : DbContext
    {
        await _container.StartAsync();

        var options = new DbContextOptionsBuilder<TDbContext>().UseNpgsql(AdminConnectionString).Options;
        await using var db = (TDbContext)Activator.CreateInstance(typeof(TDbContext), options)!;
        await db.Database.MigrateAsync();

        await ExecuteAsAdminAsync($"CREATE ROLE {ServiceRole} LOGIN PASSWORD '{ServiceRole}'");
        await ExecuteAsAdminAsync(ReadGrants());
    }

    public Task ExecuteAsAdminAsync(string sql) => ExecuteAsync(AdminConnectionString, sql);

    public Task ExecuteAsServiceAsync(string sql) => ExecuteAsync(ServiceConnectionString, sql);

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    // The same file that prepares the real databases; there psql fills in the variables.
    private string ReadGrants()
    {
        using var stream = typeof(TestDatabase).Assembly.GetManifestResourceStream("grant-service.sql")!;
        using var reader = new StreamReader(stream);
        var database = new NpgsqlConnectionStringBuilder(AdminConnectionString).Database;
        return reader.ReadToEnd()
            .Replace(":\"database\"", $"\"{database}\"")
            .Replace(":\"role\"", $"\"{ServiceRole}\"")
            .Replace(":privileges", privileges);
    }
}
