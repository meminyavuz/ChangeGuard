using ChangeGuard.Authentication;

var builder = WebApplication.CreateBuilder(args);

builder.AddIdentityTokenAuthentication();
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();

app.Run();
