using System.Diagnostics;
using System.Net;
using System.Text;
using ChangeGuard.Testing;
using RabbitMQ.Client;

namespace ChangeGuard.ApprovalService.IntegrationTests;

public class TracingTests(MessagingApiFactory factory) : IClassFixture<MessagingApiFactory>
{
    private const string Owner = "owner@example.com";
    private const string Queue = "tracing-test";

    private static string TraceParent(ActivityTraceId traceId) => $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01";

    [Fact]
    public async Task Event_carries_the_trace_of_the_request_that_caused_it()
    {
        await using var connection = await factory.Broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.ExchangeDeclareAsync("changeguard.events", ExchangeType.Topic, durable: true);
        await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false);
        await channel.QueueBindAsync(Queue, "changeguard.events", "approval.started");
        var traceId = ActivityTraceId.CreateRandom();
        var id = factory.Others.AddChangeRequest(Owner, risk: "Low");
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/change-requests/{id}/approval");
        request.Headers.Add("traceparent", TraceParent(traceId));

        var response = await factory.CreateClientAs(Owner).SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        BasicGetResult? message = null;
        for (var i = 0; i < 100 && message is null; i++)
        {
            await Task.Delay(100);
            message = await channel.BasicGetAsync(Queue, autoAck: true);
        }

        Assert.NotNull(message);
        object? header = null;
        message.BasicProperties.Headers?.TryGetValue("traceparent", out header);
        Assert.Contains(traceId.ToString(), Encoding.UTF8.GetString(header as byte[] ?? []));
        await factory.Traces.WaitForAsync(traceId, step => step.Kind == ActivityKind.Server);
        await factory.Traces.WaitForAsync(traceId, step => step.Source.Name == "Npgsql");
        await factory.Traces.WaitForAsync(traceId, step => step.Kind == ActivityKind.Producer);
    }

    [Fact]
    public async Task Health_checks_and_background_polling_are_not_traced()
    {
        var traceId = ActivityTraceId.CreateRandom();
        var client = factory.CreateClientAs(Owner);
        client.DefaultRequestHeaders.Add("traceparent", TraceParent(traceId));

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        // Long enough for the outbox to be polled more than once.
        await Task.Delay(2500);
        // Shows that tracing works at all.
        await client.GetAsync($"/api/change-requests/{Guid.NewGuid()}/approval");
        await factory.Traces.WaitForAsync(traceId, step => step.Kind == ActivityKind.Server);

        Assert.DoesNotContain(factory.Traces.All, step => Equals(step.GetTagItem("url.path"), "/health"));
        Assert.DoesNotContain(
            factory.Traces.All, step => step.Kind == ActivityKind.Client && step.ParentSpanId == default);
    }
}
