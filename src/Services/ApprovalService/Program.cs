using System.Text.Json.Serialization;
using ChangeGuard.ApprovalService.Infrastructure.Persistence;
using ChangeGuard.ApprovalService.Infrastructure.Services;
using ChangeGuard.Authentication;
using ChangeGuard.Messaging;
using ChangeGuard.Monitoring;
using ChangeGuard.ServiceClients;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddMonitoring();

var connectionString = builder.Configuration.GetConnectionString("ApprovalDb")
    ?? throw new InvalidOperationException("Connection string 'ApprovalDb' is missing.");

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(
        new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)));
builder.Services.AddDbContext<ApprovalDbContext>(options => options.UseNpgsql(connectionString));
builder.AddServiceClient<ChangeRequestClient>("ChangeRequests:BaseUrl");
// An impact analysis may take up to 15 seconds.
builder.AddServiceClient<ImpactClient>("Impact:BaseUrl", TimeSpan.FromSeconds(20));
builder.AddIdentityTokenAuthentication();
builder.AddOutboxPublisher<ApprovalDbContext>();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<ApprovalDbContext>();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();
