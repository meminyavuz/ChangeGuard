using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace ChangeGuard.Monitoring;

public static class MonitoringExtensions
{
    /// <summary>
    /// Records the way of every request through the services, the database and the message broker.
    /// Traces and logs are sent to the address in 'Monitoring:Endpoint'; without it they are not sent.
    /// The service keeps working while that address cannot be reached.
    /// </summary>
    public static void AddMonitoring(this WebApplicationBuilder builder)
    {
        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(builder.Environment.ApplicationName))
            .WithTracing(tracing => tracing
                .SetSampler(new ParentBasedSampler(new BackgroundPollingFilter()))
                .AddAspNetCoreInstrumentation(options =>
                    options.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                .AddHttpClientInstrumentation()
                // These libraries record their own steps, they only have to be switched on.
                .AddSource("Npgsql", "RabbitMQ.Client.*", "ChangeGuard.Messaging"));

        if (builder.Configuration["Monitoring:Endpoint"] is not { Length: > 0 } setting)
        {
            return;
        }

        var endpoint = new Uri(setting);
        if (endpoint.Scheme != Uri.UriSchemeHttps && !builder.Environment.IsDevelopment())
        {
            // Logs and SQL commands are sent to this address.
            throw new InvalidOperationException("Setting 'Monitoring:Endpoint' must use https outside development.");
        }

        // These steps are already part of the traces, and background polling would bury every other log.
        builder.Logging.AddFilter<OpenTelemetryLoggerProvider>(
            "Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
        builder.Logging.AddFilter<OpenTelemetryLoggerProvider>("System.Net.Http.HttpClient", LogLevel.Warning);

        telemetry
            .WithLogging(configureBuilder: null, options => options.IncludeFormattedMessage = true)
            .UseOtlpExporter(OtlpExportProtocol.Grpc, endpoint);
    }

    /// <summary>
    /// A database command outside of any request comes from a background service that looks for work
    /// every second. Recording these would bury the real requests.
    /// </summary>
    private class BackgroundPollingFilter : Sampler
    {
        public override SamplingResult ShouldSample(in SamplingParameters parameters) =>
            new(parameters.Kind == ActivityKind.Client ? SamplingDecision.Drop : SamplingDecision.RecordAndSample);
    }
}
