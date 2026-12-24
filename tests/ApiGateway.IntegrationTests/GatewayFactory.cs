using System.Net;
using System.Net.Http.Json;
using ChangeGuard.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Yarp.ReverseProxy.Forwarder;

namespace ChangeGuard.ApiGateway.IntegrationTests;

/// <summary>What a service received from the gateway.</summary>
public record ForwardedRequest(string Service, string Method, string PathAndQuery, string? Token, string? Host, string? Body);

public class GatewayFactory : WebApplicationFactory<Program>
{
    private static readonly string[] ServiceNames =
        ["identity", "catalog", "change-requests", "impact", "approvals", "notifications", "audit"];

    public const string IpHeader = "X-Test-Ip";
    public TestIdentity Identity { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        foreach (var service in ServiceNames)
        {
            builder.UseSetting($"ReverseProxy:Clusters:{service}:Destinations:default:Address", $"https://{service}.test");
        }

        builder.ConfigureTestServices(services => services
            .AddSingleton<IForwarderHttpClientFactory>(new FakeServices())
            .AddSingleton<IStartupFilter>(new ClientIp()));
        Identity.Configure(builder);
    }

    public HttpClient CreateClientAs(string email, string role = "User") =>
        Identity.SignIn(CreateClient(), email, role);

    /// <summary>Answers with the request it received. The service "audit" is down.</summary>
    private class FakeServices : HttpMessageHandler, IForwarderHttpClientFactory
    {
        public HttpMessageInvoker CreateClient(ForwarderHttpClientContext context) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "audit.test" && uri.Query == "?down=true")
            {
                throw new HttpRequestException("Connection refused");
            }

            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new ForwardedRequest(
                    uri.Host.Replace(".test", ""), request.Method.Method, uri.PathAndQuery,
                    request.Headers.Authorization?.Parameter, request.Headers.Host, body))
            };
        }
    }

    // The test server has no network, so the address of the client comes from a header.
    private class ClientIp : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, continueAsync) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[IpHeader], out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                return continueAsync(context);
            });
            next(app);
        };
    }
}
