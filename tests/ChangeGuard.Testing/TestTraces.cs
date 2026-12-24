using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace ChangeGuard.Testing;

/// <summary>
/// Collects the finished steps of every trace, as the monitoring dashboard would receive them.
/// Test classes that run at the same time see each other's steps, so look for a trace id.
/// </summary>
public class TestTraces : BaseProcessor<Activity>
{
    private readonly ConcurrentQueue<Activity> _steps = new();

    public Activity[] All => [.. _steps];

    public override void OnEnd(Activity step) => _steps.Enqueue(step);

    public void Configure(IServiceCollection services) =>
        services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(this));

    /// <summary>Waits until the trace contains a step that matches.</summary>
    public async Task<Activity> WaitForAsync(ActivityTraceId traceId, Func<Activity, bool> matches)
    {
        for (var i = 0; i < 100; i++)
        {
            if (All.FirstOrDefault(step => step.TraceId == traceId && matches(step)) is { } found)
            {
                return found;
            }

            await Task.Delay(100);
        }

        var steps = All.Where(step => step.TraceId == traceId).Select(step => step.DisplayName);
        throw new TimeoutException($"The step is missing. The trace contains: {string.Join(", ", steps)}");
    }
}
