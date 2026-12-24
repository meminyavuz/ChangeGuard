using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace ChangeGuard.ApiGateway;

/// <summary>The counters live in memory, so every instance of the gateway counts for itself.</summary>
public static class RateLimits
{
    private const string SignInPolicy = "sign-in";

    public static void AddRateLimits(this WebApplicationBuilder builder)
    {
        var requestsPerMinute = builder.Configuration.GetValue("RateLimits:RequestsPerMinute", 300);
        var signInsPerMinute = builder.Configuration.GetValue("RateLimits:SignInsPerMinute", 20);

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var delay))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        Math.Ceiling(delay.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                return ValueTask.CompletedTask;
            };
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                PerMinute(context.User.FindFirstValue("sub") ?? ClientNetwork(context), requestsPerMinute));
            // Slows down guessing passwords for many accounts, which the lockout per account does not stop.
            options.AddPolicy(SignInPolicy, context => PerMinute(ClientNetwork(context), signInsPerMinute));
        });
    }

    private static RateLimitPartition<string> PerMinute(string key, int limit) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromMinutes(1)
        });

    private static string ClientNetwork(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        // One IPv6 customer usually owns a whole /64 network and can change the rest of the address freely.
        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPAddress([.. address.GetAddressBytes()[..8], .. new byte[8]]).ToString()
            : address.ToString();
    }
}
