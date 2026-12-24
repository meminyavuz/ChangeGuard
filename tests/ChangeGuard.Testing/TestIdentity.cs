using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ChangeGuard.Testing;

/// <summary>Stands in for the Identity Service: issues tokens and publishes the key that validates them.</summary>
public class TestIdentity
{
    private const string Url = "https://identity.test";
    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "identity-key" };

    /// <summary>The same email always gets the same user id.</summary>
    public static Guid UserId(string email) => new(MD5.HashData(Encoding.UTF8.GetBytes(email)));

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
            SigningCredentials = new SigningCredentials(key ?? _key, SecurityAlgorithms.RsaSha256)
        });

    public HttpClient SignIn(HttpClient client, string email = "user@example.com", string role = "User")
    {
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(email: email, role: role));
        return client;
    }

    /// <summary>The token of a program instead of a person.</summary>
    public string CreateClientToken(params string[] permissions) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "changeguard-identity",
            Audience = "changeguard-clients",
            Claims = new Dictionary<string, object>
            {
                ["sub"] = Guid.NewGuid().ToString(),
                ["name"] = "test-ci",
                ["permission"] = permissions
            },
            Expires = DateTime.UtcNow.AddMinutes(15),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256)
        });

    public HttpClient SignInClient(HttpClient client, params string[] permissions)
    {
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateClientToken(permissions));
        return client;
    }

    /// <summary>Makes the service under test trust the tokens of this identity.</summary>
    public void Configure(IWebHostBuilder builder) =>
        builder
            .UseSetting("Jwt:MetadataAddress", $"{Url}/.well-known/openid-configuration")
            .ConfigureTestServices(services => services.ConfigureAll<JwtBearerOptions>(
                options => options.BackchannelHttpHandler = new MetadataHandler(_key)));

    private class MetadataHandler(RsaSecurityKey key) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var parameters = key.Rsa.ExportParameters(false);
            object? body = request.RequestUri!.AbsolutePath switch
            {
                "/.well-known/openid-configuration" => new
                {
                    issuer = "changeguard-identity",
                    jwks_uri = $"{Url}/.well-known/jwks.json"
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
