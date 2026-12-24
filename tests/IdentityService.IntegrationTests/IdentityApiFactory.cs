using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ChangeGuard.IdentityService.Infrastructure.Email;
using ChangeGuard.IdentityService.Infrastructure.Identity;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ChangeGuard.IdentityService.IntegrationTests;

public record SentEmail(string To, string Subject, string Text)
{
    public string? Code => Regex.Match(Text, "[A-Za-z0-9_-]{43}") is { Success: true } match ? match.Value : null;
}

public class FakeEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<SentEmail> _sent = new();

    public bool Down { get; set; }

    public Task SendAsync(string to, string subject, string text, CancellationToken cancellationToken)
    {
        if (Down || to.StartsWith("undeliverable"))
        {
            throw new EmailNotSentException("No answer", new IOException());
        }

        _sent.Enqueue(new SentEmail(to, subject, text));
        return Task.CompletedTask;
    }

    public SentEmail[] To(string email) =>
        [.. _sent.Where(m => string.Equals(m.To, email, StringComparison.OrdinalIgnoreCase))];
}

public class IdentityApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private record ConfirmResponse(Guid Id);
    private record LoginResponse(string AccessToken);

    public TestDatabase Database { get; } = new();
    public FakeEmailSender Emails { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:IdentityDb", Database.ServiceConnectionString)
            .UseSetting("Jwt:PrivateKey", Convert.ToBase64String(RSA.Create(2048).ExportPkcs8PrivateKey()))
            .UseSetting("Smtp:Host", "smtp.test")
            .UseSetting("Smtp:From", "no-reply@changeguard.test")
            .UseBroker()
            .ConfigureTestServices(services => services.AddSingleton<IEmailSender>(Emails));

    /// <summary>Creates an account the way a user does: with the code from the email.</summary>
    public async Task<Guid> CreateAccountAsync(string email, string password)
    {
        var client = CreateClient();
        var registered = await client.PostAsJsonAsync("/api/auth/register", new { email });
        Assert.Equal(HttpStatusCode.Accepted, registered.StatusCode);
        var confirmed = await client.PostAsJsonAsync(
            "/api/auth/confirm", new { code = Emails.To(email)[^1].Code, password });
        Assert.Equal(HttpStatusCode.Created, confirmed.StatusCode);
        return (await confirmed.Content.ReadFromJsonAsync<ConfirmResponse>())!.Id;
    }

    public async Task<(Guid Id, string Token)> CreateAdminAsync(string email)
    {
        const string password = "Test123!";
        var id = await CreateAccountAsync(email, password);
        using (var scope = Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var result = await users.AddToRoleAsync((await users.FindByIdAsync(id.ToString()))!, RoleNames.Admin);
            Assert.True(result.Succeeded);
        }

        var login = await CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password });
        return (id, (await login.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken);
    }

    public Task InitializeAsync() => Database.StartAsync<IdentityDbContext>();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await Database.DisposeAsync();
    }
}
