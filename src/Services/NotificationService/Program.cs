using ChangeGuard.Authentication;
using ChangeGuard.NotificationService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("NotificationDb")
    ?? throw new InvalidOperationException("Connection string 'NotificationDb' is missing.");

builder.Services.AddControllers();
builder.Services.AddDbContext<NotificationDbContext>(options => options.UseNpgsql(connectionString));
builder.AddIdentityTokenAuthentication();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<NotificationDbContext>();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();
