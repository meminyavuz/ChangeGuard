using System.Text.Json.Serialization;
using ChangeGuard.Authentication;
using ChangeGuard.ChangeRequestService.Infrastructure.Catalog;
using ChangeGuard.ChangeRequestService.Infrastructure.Persistence;
using ChangeGuard.Messaging;
using ChangeGuard.Monitoring;
using ChangeGuard.ServiceClients;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddMonitoring();

var connectionString = builder.Configuration.GetConnectionString("ChangeRequestDb")
    ?? throw new InvalidOperationException("Connection string 'ChangeRequestDb' is missing.");

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(
        new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)));
builder.Services.AddDbContext<ChangeRequestDbContext>(options => options.UseNpgsql(connectionString));
builder.AddServiceClient<CatalogClient>("Catalog:BaseUrl");
builder.AddIdentityTokenAuthentication();
builder.AddOutboxPublisher<ChangeRequestDbContext>();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<ChangeRequestDbContext>();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();
