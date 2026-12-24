using System.Text.Json.Serialization;
using ChangeGuard.Authentication;
using ChangeGuard.Messaging;
using ChangeGuard.Monitoring;
using ChangeGuard.NotificationService.Application;
using ChangeGuard.NotificationService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddMonitoring();

var connectionString = builder.Configuration.GetConnectionString("NotificationDb")
    ?? throw new InvalidOperationException("Connection string 'NotificationDb' is missing.");

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(
        new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)));
builder.Services.AddDbContext<NotificationDbContext>(options => options.UseNpgsql(connectionString));
builder.AddIdentityTokenAuthentication();
builder.AddEventConsumer<ApprovalEventHandler>(
    "notification-service", ApprovalEventHandler.Started, ApprovalEventHandler.Completed);
builder.Services.AddHealthChecks()
    .AddDbContextCheck<NotificationDbContext>();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();
