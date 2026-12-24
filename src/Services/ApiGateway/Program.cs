using ChangeGuard.ApiGateway;
using ChangeGuard.Authentication;
using ChangeGuard.Monitoring;
using Yarp.ReverseProxy.Transforms;

var builder = WebApplication.CreateBuilder(args);

builder.AddMonitoring();

var proxy = builder.Configuration.GetSection("ReverseProxy");
foreach (var service in proxy.GetSection("Routes").GetChildren().Select(route => route["ClusterId"]).Distinct())
{
    var setting = $"ReverseProxy:Clusters:{service}:Destinations:default:Address";
    if (!Uri.TryCreate(builder.Configuration[setting], UriKind.Absolute, out var address))
    {
        throw new InvalidOperationException($"Setting '{setting}' is missing.");
    }

    if (address.Scheme != Uri.UriSchemeHttps && !builder.Environment.IsDevelopment())
    {
        // User tokens are sent to this address.
        throw new InvalidOperationException($"Setting '{setting}' must use https outside development.");
    }
}

builder.Services.AddReverseProxy()
    .LoadFromConfig(proxy)
    // Services build links from the host, and these must point to the gateway.
    .AddTransforms(context => context.AddOriginalHost());
builder.AddIdentityTokenAuthentication();
builder.AddRateLimits();
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseWebAppFiles();
app.UseAuthentication();
// After authentication, because users are counted one by one, and before authorization,
// so that rejected requests count too.
app.UseRateLimiter();
app.UseAuthorization();

app.MapReverseProxy();
app.MapHealthChecks("/health").AllowAnonymous().DisableRateLimiting();
app.MapWebAppPages();

app.Run();
