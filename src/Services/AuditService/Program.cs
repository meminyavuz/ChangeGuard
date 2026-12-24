using ChangeGuard.AuditService.Application;
using ChangeGuard.AuditService.Infrastructure.Persistence;
using ChangeGuard.Authentication;
using ChangeGuard.Messaging;
using ChangeGuard.Monitoring;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddMonitoring();

var connectionString = builder.Configuration.GetConnectionString("AuditDb")
    ?? throw new InvalidOperationException("Connection string 'AuditDb' is missing.");

builder.Services.AddControllers();
builder.Services.AddDbContext<AuditDbContext>(options => options.UseNpgsql(connectionString));
builder.AddIdentityTokenAuthentication();
// Its queue receives every event of every service.
builder.AddEventConsumer<AuditEventHandler>("audit-service");
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AuditDbContext>();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();
