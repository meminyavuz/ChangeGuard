using System.Text.Json.Serialization;
using ChangeGuard.Authentication;
using ChangeGuard.ChangeRequestService.Infrastructure.Catalog;
using ChangeGuard.ChangeRequestService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ChangeRequestDb")
    ?? throw new InvalidOperationException("Connection string 'ChangeRequestDb' is missing.");
var catalogUrl = new Uri(builder.Configuration["Catalog:BaseUrl"]
    ?? throw new InvalidOperationException("Setting 'Catalog:BaseUrl' is missing."));
if (catalogUrl.Scheme != Uri.UriSchemeHttps && !builder.Environment.IsDevelopment())
{
    // User tokens are sent to this address.
    throw new InvalidOperationException("Setting 'Catalog:BaseUrl' must use https outside development.");
}

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(
        new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)));
builder.Services.AddDbContext<ChangeRequestDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddHttpClient<CatalogClient>(client =>
{
    client.BaseAddress = catalogUrl;
    client.Timeout = TimeSpan.FromSeconds(5);
});
builder.AddIdentityTokenAuthentication();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<ChangeRequestDbContext>();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();
