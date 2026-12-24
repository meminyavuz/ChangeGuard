using ChangeGuard.ApprovalService.Infrastructure.Persistence;
using ChangeGuard.Authentication;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ApprovalDb")
    ?? throw new InvalidOperationException("Connection string 'ApprovalDb' is missing.");

builder.Services.AddDbContext<ApprovalDbContext>(options => options.UseNpgsql(connectionString));
builder.AddIdentityTokenAuthentication();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<ApprovalDbContext>();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();

app.Run();
