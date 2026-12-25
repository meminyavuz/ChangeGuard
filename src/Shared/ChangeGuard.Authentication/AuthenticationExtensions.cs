using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;

namespace ChangeGuard.Authentication;

public static class AuthenticationExtensions
{
    private const string UserAudience = "changeguard";

    /// <summary>
    /// Accepts tokens issued by the Identity Service and requires the token of a user on every endpoint
    /// that does not explicitly allow anonymous access. The token of a program is only accepted
    /// on endpoints whose policy comes from <see cref="ClientPermissions"/>.
    /// </summary>
    public static void AddIdentityTokenAuthentication(this WebApplicationBuilder builder)
    {
        var metadataAddress = builder.Configuration["Jwt:MetadataAddress"]
            ?? throw new InvalidOperationException("Setting 'Jwt:MetadataAddress' is missing.");

        void Configure(JwtBearerOptions options, string audience)
        {
            // The signing keys are downloaded from the Identity Service and cached.
            options.MetadataAddress = metadataAddress;
            options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = "changeguard-identity",
                ValidAudience = audience,
                RoleClaimType = "role",
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ClockSkew = TimeSpan.FromSeconds(30)
            };
        }

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options => Configure(options, UserAudience))
            .AddJwtBearer(ClientPermissions.Scheme, options => Configure(options, "changeguard-clients"));

        var authorization = builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        foreach (var permission in ClientPermissions.All)
        {
            authorization.AddPolicy(permission, policy => policy
                .AddAuthenticationSchemes(ClientPermissions.Scheme)
                .RequireClaim("permission", permission));
        }

        authorization.AddPolicy(ClientPermissions.UserOrReadImpact, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme, ClientPermissions.Scheme)
            .RequireAssertion(context =>
                context.User.HasClaim("aud", UserAudience)
                || context.User.HasClaim("permission", ClientPermissions.ReadImpact)));
    }
}
