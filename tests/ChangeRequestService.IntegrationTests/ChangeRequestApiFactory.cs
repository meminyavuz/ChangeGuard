using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using ChangeGuard.ChangeRequestService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.PostgreSql;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

public class ChangeRequestApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string IdentityUrl = "https://identity.test";
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();
    private readonly RsaSecurityKey _identityKey = new(RSA.Create(2048)) { KeyId = "identity-key" };

    public FakeCatalog Catalog { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:ChangeRequestDb", _postgres.GetConnectionString())
            .UseSetting("Jwt:MetadataAddress", $"{IdentityUrl}/.well-known/openid-configuration")
            .UseSetting("Catalog:BaseUrl", "https://catalog.test")
            .ConfigureTestServices(services =>
            {
                services.Configure<JwtBearerOptions>(
                    JwtBearerDefaults.AuthenticationScheme,
                    options => options.BackchannelHttpHandler = new FakeIdentity(_identityKey));
                services.AddHttpClient("CatalogClient").ConfigurePrimaryHttpMessageHandler(() => Catalog);
            });

    public HttpClient CreateClientAs(string email, string role = "User")
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(email: email, role: role));
        return client;
    }

    public string CreateToken(
        SecurityKey? key = null,
        string issuer = "changeguard-identity",
        string audience = "changeguard",
        int expiresInMinutes = 15,
        string email = "user@example.com",
        string role = "User") =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = UserId(email).ToString(),
                ["email"] = email,
                ["role"] = role
            },
            NotBefore = DateTime.UtcNow.AddHours(-1),
            Expires = DateTime.UtcNow.AddMinutes(expiresInMinutes),
            SigningCredentials = new SigningCredentials(key ?? _identityKey, SecurityAlgorithms.RsaSha256)
        });

    // The same email always gets the same user id.
    public static Guid UserId(string email) => new(MD5.HashData(Encoding.UTF8.GetBytes(email)));

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ChangeRequestDbContext>().Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private class FakeIdentity(RsaSecurityKey key) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var parameters = key.Rsa.ExportParameters(false);
            object? body = request.RequestUri!.AbsolutePath switch
            {
                "/.well-known/openid-configuration" => new
                {
                    issuer = "changeguard-identity",
                    jwks_uri = $"{IdentityUrl}/.well-known/jwks.json"
                },
                "/.well-known/jwks.json" => new
                {
                    keys = new[]
                    {
                        new
                        {
                            kty = "RSA",
                            use = "sig",
                            alg = "RS256",
                            kid = key.KeyId,
                            n = Base64UrlEncoder.Encode(parameters.Modulus),
                            e = Base64UrlEncoder.Encode(parameters.Exponent)
                        }
                    }
                },
                _ => null
            };

            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
        }
    }
}
