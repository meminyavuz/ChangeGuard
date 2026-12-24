using System.Diagnostics;

namespace ChangeGuard.NotificationService.IntegrationTests;

public class TracingTests(MessagingApiFactory factory) : IClassFixture<MessagingApiFactory>
{
    [Fact]
    public async Task Handling_an_event_belongs_to_the_trace_of_its_sender()
    {
        factory.CreateClient();
        using var sender = new Activity("sender") { ActivityTraceFlags = ActivityTraceFlags.Recorded }.Start();

        await factory.Broker.PublishAsync("approval.started", new
        {
            changeRequestId = Guid.NewGuid(),
            title = "Drop Fax column",
            requesterId = Guid.NewGuid(),
            risk = "High",
            affectedTeams = new[] { "Finance" }
        });
        await factory.Broker.PublishAsync("approval.started", "{ not json");

        var handled = await factory.Traces.WaitForAsync(
            sender.TraceId, step => step.Kind == ActivityKind.Consumer && step.Status == ActivityStatusCode.Unset);
        await factory.Traces.WaitForAsync(
            sender.TraceId, step => step.Source.Name == "Npgsql" && step.ParentSpanId == handled.SpanId);
        await factory.Traces.WaitForAsync(
            sender.TraceId, step => step.Kind == ActivityKind.Consumer && step.Status == ActivityStatusCode.Error);
    }
}
