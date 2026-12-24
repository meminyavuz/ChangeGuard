using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ChangeGuard.IdentityService.Infrastructure.Identity;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Npgsql;

namespace ChangeGuard.IdentityService.IntegrationTests;

public class RoleTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string Password = "Test123!";
    private readonly HttpClient _client = factory.CreateClient();

    private record LoginResponse(string AccessToken);

    private Task<Guid> Register(string email) => factory.CreateAccountAsync(email, Password);

    private static async Task<string> GetToken(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken;
    }

    private static string[] RolesIn(string token) =>
        new JsonWebToken(token).Claims.Where(c => c.Type == "role").Select(c => c.Value).Order().ToArray();

    private async Task<(Guid Id, string Token)> CreateAdmin(string email)
    {
        var id = await Register(email);
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var result = await users.AddToRoleAsync((await users.FindByIdAsync(id.ToString()))!, "Admin");
            Assert.True(result.Succeeded);
        }

        return (id, await GetToken(_client, email));
    }

    private async Task RemoveAllAdmins()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await db.UserRoles
            .Where(ur => db.Roles.Any(r => r.Id == ur.RoleId && r.Name == "Admin"))
            .ExecuteDeleteAsync();
    }

    private async Task<HttpStatusCode> Send(HttpMethod method, Guid userId, string role, string? token)
    {
        var request = new HttpRequestMessage(method, $"/api/users/{userId}/roles/{role}");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return (await _client.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task New_user_gets_only_the_user_role()
    {
        await Register("newrole@example.com");

        Assert.Equal(["User"], RolesIn(await GetToken(_client, "newrole@example.com")));
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task Role_endpoint_requires_the_admin_role(string method)
    {
        var email = $"plain-{method}@example.com";
        var id = await Register(email);
        var token = await GetToken(_client, email);

        Assert.Equal(HttpStatusCode.Unauthorized, await Send(new HttpMethod(method), id, "Admin", null));
        Assert.Equal(HttpStatusCode.Forbidden, await Send(new HttpMethod(method), id, "Admin", token));
    }

    [Fact]
    public async Task Admin_can_grant_and_revoke_a_role_repeatedly()
    {
        var admin = await CreateAdmin("granter@example.com");
        var id = await Register("target@example.com");

        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Put, id, "Admin", admin.Token));
        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Put, id, "Admin", admin.Token));
        Assert.Equal(["Admin", "User"], RolesIn(await GetToken(_client, "target@example.com")));

        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Delete, id, "Admin", admin.Token));
        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Delete, id, "Admin", admin.Token));
        Assert.Equal(["User"], RolesIn(await GetToken(_client, "target@example.com")));
    }

    [Fact]
    public async Task Admin_can_grant_and_revoke_the_approver_role()
    {
        var admin = await CreateAdmin("approver-admin@example.com");
        var id = await Register("approver@example.com");

        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Put, id, "Approver", admin.Token));
        var approverToken = await GetToken(_client, "approver@example.com");
        Assert.Equal(["Approver", "User"], RolesIn(approverToken));
        Assert.DoesNotContain("Approver", RolesIn(admin.Token));
        Assert.Equal(HttpStatusCode.Forbidden, await Send(HttpMethod.Put, id, "Admin", approverToken));

        // Only the last admin is protected; the only approver can be removed.
        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Delete, id, "Approver", admin.Token));
        Assert.Equal(["User"], RolesIn(await GetToken(_client, "approver@example.com")));
    }

    [Fact]
    public async Task Unknown_user_or_role_returns_not_found()
    {
        var admin = await CreateAdmin("notfound@example.com");

        Assert.Equal(HttpStatusCode.NotFound, await Send(HttpMethod.Put, Guid.NewGuid(), "Admin", admin.Token));
        Assert.Equal(HttpStatusCode.NotFound, await Send(HttpMethod.Put, admin.Id, "Unknown", admin.Token));
    }

    [Fact]
    public async Task Last_admin_cannot_be_removed()
    {
        await RemoveAllAdmins();
        var admin = await CreateAdmin("last@example.com");

        Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Delete, admin.Id, "Admin", admin.Token));
        Assert.Contains("Admin", RolesIn(await GetToken(_client, "last@example.com")));
    }

    [Fact]
    public async Task Two_admins_removed_at_the_same_time_leave_one_admin()
    {
        for (var i = 0; i < 5; i++)
        {
            await RemoveAllAdmins();
            var first = await CreateAdmin($"race-a{i}@example.com");
            var second = await CreateAdmin($"race-b{i}@example.com");

            var results = await Task.WhenAll(
                Send(HttpMethod.Delete, second.Id, "Admin", first.Token),
                Send(HttpMethod.Delete, first.Id, "Admin", second.Token));

            Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], results.Order());
        }
    }

    [Fact]
    public async Task Configured_email_becomes_admin_at_startup()
    {
        await Register("bootstrap@example.com");

        using var restarted = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Identity:AdminEmail", "bootstrap@example.com"));
        var token = await GetToken(restarted.CreateClient(), "bootstrap@example.com");

        Assert.Equal(["Admin", "User"], RolesIn(token));
    }

    [Fact]
    public async Task Account_with_an_unproven_email_does_not_become_admin()
    {
        await Register("unproven@example.com");
        await factory.Database.ExecuteAsAdminAsync(
            """UPDATE "AspNetUsers" SET "EmailConfirmed" = false WHERE "Email" = 'unproven@example.com' """);

        using var restarted = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Identity:AdminEmail", "unproven@example.com"));

        Assert.Equal(["User"], RolesIn(await GetToken(restarted.CreateClient(), "unproven@example.com")));
    }

    [Fact]
    public async Task Service_starts_when_configured_admin_is_not_registered()
    {
        using var restarted = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Identity:AdminEmail", "missing@example.com"));

        var response = await restarted.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Migration_gives_existing_users_the_user_role()
    {
        var connection = new NpgsqlConnectionStringBuilder(factory.Database.AdminConnectionString)
        {
            Database = "existing_users"
        };
        await using var db = new IdentityDbContext(
            new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connection.ConnectionString).Options);
        await db.Database.MigrateAsync("InitialIdentity");
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = "old@example.com" };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        await db.Database.MigrateAsync();

        var roles = await db.UserRoles
            .Where(ur => ur.UserId == user.Id)
            .Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name)
            .ToListAsync();
        Assert.Equal(["User"], roles);
    }

    [Fact]
    public async Task Role_changes_are_published_once()
    {
        var admin = await CreateAdmin("events-admin@example.com");
        var id = await Register("events-target@example.com");
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Put, id, "approver", admin.Token));
        }

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Delete, id, "approver", admin.Token));
        }

        var events = await factory.Services.OutboxEventsAsync<IdentityDbContext>(id);
        Assert.Equal(["role.granted", "role.revoked"], events.Select(e => e.Type));
        Assert.All(events, e => Assert.Equal(
            ("events-admin@example.com", "events-target@example.com", "Approver"),
            (e.ActorName, e.Text("userEmail"), e.Text("role"))));
    }

    [Fact]
    public async Task Admin_from_the_settings_is_published_as_a_system_action()
    {
        var id = await Register("events-bootstrap@example.com");
        using var restarted = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Identity:AdminEmail", "events-bootstrap@example.com"));
        restarted.CreateClient();

        var published = Assert.Single(await factory.Services.OutboxEventsAsync<IdentityDbContext>(id));
        Assert.Equal(("role.granted", "system", "Admin"), (published.Type, published.ActorName, published.Text("role")));
    }
}
