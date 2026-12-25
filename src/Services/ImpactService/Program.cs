using System.Text.Json.Serialization;
using ChangeGuard.Authentication;
using ChangeGuard.ImpactService.Application;
using ChangeGuard.ImpactService.Infrastructure.Services;
using ChangeGuard.Monitoring;
using ChangeGuard.ServiceClients;

var builder = WebApplication.CreateBuilder(args);

builder.AddMonitoring();

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(
        new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)));
builder.AddServiceClient<CatalogClient>("Catalog:BaseUrl");
builder.AddServiceClient<ChangeRequestClient>("ChangeRequests:BaseUrl");
builder.Services.AddScoped<ImpactAnalyzer>();
builder.AddIdentityTokenAuthentication();
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();
