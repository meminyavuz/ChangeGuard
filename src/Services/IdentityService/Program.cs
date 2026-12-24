using System.Security.Cryptography;
using ChangeGuard.IdentityService.Infrastructure.Email;
using ChangeGuard.IdentityService.Infrastructure.Identity;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using ChangeGuard.IdentityService.Infrastructure.Security;
using ChangeGuard.Messaging;
using ChangeGuard.Monitoring;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.AddMonitoring();

var connectionString = builder.Configuration.GetConnectionString("IdentityDb")
    ?? throw new InvalidOperationException("Connection string 'IdentityDb' is missing.");
var privateKey = builder.Configuration["Jwt:PrivateKey"]
    ?? throw new InvalidOperationException("Setting 'Jwt:PrivateKey' is missing.");

var rsa = RSA.Create();
rsa.ImportPkcs8PrivateKey(Convert.FromBase64String(privateKey), out _);
var signingKey = new RsaSecurityKey(rsa);
signingKey.KeyId = Base64UrlEncoder.Encode(signingKey.ComputeJwkThumbprint());

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddDbContext<IdentityDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.User.AllowedUserNameCharacters = string.Empty;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<IdentityDbContext>();

var smtp = builder.Configuration.GetSection("Smtp");
builder.Services.AddSingleton<IEmailSender>(new SmtpEmailSender(new SmtpSettings(
    smtp["Host"] ?? throw new InvalidOperationException("Setting 'Smtp:Host' is missing."),
    smtp.GetValue("Port", 587),
    smtp["From"] ?? throw new InvalidOperationException("Setting 'Smtp:From' is missing."),
    smtp["UserName"],
    smtp["Password"],
    RequireTls: !builder.Environment.IsDevelopment())));
builder.Services.AddSingleton(new JwtTokenService(signingKey));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = JwtTokenService.Issuer,
            ValidAudience = JwtTokenService.Audience,
            RoleClaimType = JwtTokenService.RoleClaimType,
            IssuerSigningKey = new RsaSecurityKey(rsa.ExportParameters(false)) { KeyId = signingKey.KeyId },
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });
builder.Services.AddAuthorization();
builder.AddOutboxPublisher<IdentityDbContext>();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<IdentityDbContext>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

await app.GrantConfiguredAdminAsync();

app.Run();
