using System.Text.Json.Serialization;
using ChangeGuard.Authentication;
using ChangeGuard.ImpactService.Application;
using ChangeGuard.ImpactService.Infrastructure.Services;

var builder = WebApplication.CreateBuilder(args);

var catalogUrl = GetServiceUrl("Catalog:BaseUrl");
var changeRequestsUrl = GetServiceUrl("ChangeRequests:BaseUrl");

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddHttpClient<CatalogClient>(client => Configure(client, catalogUrl));
builder.Services.AddHttpClient<ChangeRequestClient>(client => Configure(client, changeRequestsUrl));
builder.Services.AddScoped<ImpactAnalyzer>();
builder.AddIdentityTokenAuthentication();
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();

Uri GetServiceUrl(string setting)
{
    var url = new Uri(builder.Configuration[setting]
        ?? throw new InvalidOperationException($"Setting '{setting}' is missing."));

    // User tokens are sent to this address.
    return url.Scheme == Uri.UriSchemeHttps || builder.Environment.IsDevelopment()
        ? url
        : throw new InvalidOperationException($"Setting '{setting}' must use https outside development.");
}

static void Configure(HttpClient client, Uri url)
{
    client.BaseAddress = url;
    client.Timeout = TimeSpan.FromSeconds(5);
}
