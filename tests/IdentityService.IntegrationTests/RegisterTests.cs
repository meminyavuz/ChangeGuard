using System.Net;
using System.Net.Http.Json;
using ChangeGuard.Testing;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace ChangeGuard.IdentityService.IntegrationTests;

public class IdentityApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseEnvironment("Testing").UseBroker().UseSetting("ConnectionStrings:IdentityDb", _postgres.GetConnectionString()).UseSetting("Jwt:PrivateKey", Convert.ToBase64String(System.Security.Cryptography.RSA.Create(2048).ExportPkcs8PrivateKey()));

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await db.Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

public class RegisterTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private Task<HttpResponseMessage> Register(string email, string password) =>
        _client.PostAsJsonAsync("/api/auth/register", new { email, password });

    [Fact]
    public async Task Valid_request_returns_created()
    {
        var response = await Register("new@example.com", "Test123!");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Duplicate_email_returns_conflict()
    {
        var first = await Register("dup@example.com", "Test123!");
        var second = await Register("DUP@example.com", "Test123!");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Email_with_apostrophe_returns_created()
    {
        var response = await Register("o'brien@example.com", "Test123!");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("weak@example.com", "123")]
    [InlineData("not-an-email", "Test123!")]
    public async Task Invalid_input_returns_bad_request(string email, string password)
    {
        var response = await Register(email, password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}


