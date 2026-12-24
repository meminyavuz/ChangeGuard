using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ChangeGuard.NotificationService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace ChangeGuard.NotificationService.IntegrationTests;

public class MessagingApiFactory : NotificationApiFactory
{
    public TestBroker Broker { get; } = new();

    protected override int RabbitMqPort => Broker.Port;

    public override async Task InitializeAsync()
    {
        await Broker.StartAsync();
        await base.InitializeAsync();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await Broker.DisposeAsync();
    }
}

public class NotificationTests(MessagingApiFactory factory) : IClassFixture<MessagingApiFactory>
{
    private const string Url = "/api/notifications";
    private const string DeadLetterQueue = "notification-service.dead";

    private record Notification(
        Guid Id, string Type, Guid ChangeRequestId, string Title, string[] Teams, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);
    private record PageResponse(Notification[] Items, int Page, int PageSize, int TotalCount, int UnreadCount);

    // Each test uses its own users and team, because the tests share one database.
    private readonly string _test = Guid.NewGuid().ToString("N");
    private string Email(string name) => $"{name}-{_test}@example.com";
    private string Team => $"Team {_test}";

    private async Task<HttpClient> Follower(string name, string? team = null)
    {
        var client = factory.CreateClientAs(Email(name));
        var response = await client.PostAsJsonAsync("/api/team-subscriptions", new { team = team ?? Team });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return client;
    }

    private object Started(Guid changeRequestId, params string[] teams) => new
    {
        changeRequestId,
        title = "Drop Fax column",
        requesterId = TestIdentity.UserId(Email("requester")),
        risk = "High",
        affectedTeams = teams
    };

    private object Completed(Guid changeRequestId, string status, params string[] teams) => new
    {
        changeRequestId,
        title = "Drop Fax column",
        requesterId = TestIdentity.UserId(Email("requester")),
        status,
        affectedTeams = teams
    };

    private async Task Publish(string type, object body, Guid? id = null)
    {
        await using var connection = await factory.Broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true));
        await channel.ExchangeDeclareAsync("changeguard.events", ExchangeType.Topic, durable: true);
        var properties = new BasicProperties
        {
            MessageId = (id ?? Guid.NewGuid()).ToString(),
            Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            Persistent = true
        };
        var bytes = Encoding.UTF8.GetBytes(body as string ?? JsonSerializer.Serialize(body));
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                // Mandatory: fails until the service has created and bound its queue.
                await channel.BasicPublishAsync("changeguard.events", type, mandatory: true, properties, bytes);
                return;
            }
            catch (PublishException) when (attempt < 100)
            {
                await Task.Delay(100);
            }
        }
    }

    private static async Task<PageResponse> List(HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<PageResponse>(Url + query))!;

    private static async Task<PageResponse> WaitFor(HttpClient client, int count)
    {
        for (var i = 0; i < 200; i++)
        {
            var page = await List(client);
            if (page.TotalCount >= count)
            {
                return page;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"Fewer than {count} notifications arrived.");
    }

    [Fact]
    public async Task Followers_hear_about_start_and_result_and_the_requester_about_the_result()
    {
        var follower = await Follower("follower", Team.ToUpperInvariant());
        var stranger = await Follower("stranger", "Another team");
        var requester = factory.CreateClientAs(Email("requester"));
        var id = Guid.NewGuid();

        await Publish("approval.started", Started(id, Team, "Finance"));
        var started = Assert.Single((await WaitFor(follower, 1)).Items);
        Assert.Equal(("ApprovalStarted", id, "Drop Fax column"), (started.Type, started.ChangeRequestId, started.Title));
        Assert.Equal([Team], started.Teams);
        Assert.Null(started.ReadAt);
        Assert.Empty((await List(requester)).Items);

        await Publish("approval.completed", Completed(id, "Approved", Team, "Finance"));
        var result = Assert.Single((await WaitFor(requester, 1)).Items);
        Assert.Equal("ChangeApproved", result.Type);
        Assert.Empty(result.Teams);
        Assert.Equal("ChangeApproved", (await WaitFor(follower, 2)).Items[0].Type);
        Assert.Empty((await List(stranger)).Items);
    }

    [Fact]
    public async Task Requester_who_follows_an_affected_team_gets_one_notification()
    {
        var requester = await Follower("requester");

        await Publish("approval.completed", Completed(Guid.NewGuid(), "Rejected", Team));

        var notification = Assert.Single((await WaitFor(requester, 1)).Items);
        Assert.Equal("ChangeRejected", notification.Type);
        Assert.Equal([Team], notification.Teams);
    }

    [Fact]
    public async Task Repeated_event_is_ignored()
    {
        var follower = await Follower("follower");
        var (eventId, first, second) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await Publish("approval.started", Started(first, Team), eventId);
        await Publish("approval.started", Started(first, Team), eventId);
        await Publish("approval.started", Started(second, Team));

        await WaitFor(follower, 2);
        Assert.Equal([first, second], (await List(follower)).Items.Select(n => n.ChangeRequestId).OrderBy(id => id == second));
    }

    [Fact]
    public async Task Unreadable_event_is_set_aside_and_does_not_block_the_next_one()
    {
        var follower = await Follower("follower");
        await using var connection = await factory.Broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();

        await Publish("approval.started", "{ not json");
        await Publish("approval.started", new { title = "No change request id" });
        await Publish("approval.completed", Completed(Guid.NewGuid(), "Postponed", Team));
        await Publish("approval.started", Started(Guid.NewGuid(), Team));

        Assert.Single((await WaitFor(follower, 1)).Items);
        Assert.Equal(3u, await channel.MessageCountAsync(DeadLetterQueue));
    }

    [Fact]
    public async Task Event_is_kept_while_the_database_fails_and_the_broker_restarts()
    {
        var follower = await Follower("follower");
        await Sql("""ALTER TABLE "Notifications" RENAME TO "Unavailable" """);
        await Publish("approval.started", Started(Guid.NewGuid(), Team));
        await Task.Delay(1000);
        await Sql("""ALTER TABLE "Unavailable" RENAME TO "Notifications" """);
        await WaitFor(follower, 1);

        await factory.Broker.StopAsync();
        Assert.Equal(1, (await List(follower)).TotalCount);
        await factory.Broker.StartAsync();
        await Publish("approval.started", Started(Guid.NewGuid(), Team));

        await WaitFor(follower, 2);
    }

    private async Task Sql(string sql)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotificationDbContext>().Database.ExecuteSqlRawAsync(sql);
    }

    [Fact]
    public async Task Notifications_can_be_marked_as_read_by_their_owner_only()
    {
        var follower = await Follower("follower");
        await Publish("approval.started", Started(Guid.NewGuid(), Team));
        await Publish("approval.started", Started(Guid.NewGuid(), Team));
        var page = await WaitFor(follower, 2);
        Assert.Equal(2, page.UnreadCount);
        var id = page.Items[0].Id;

        var other = factory.CreateClientAs(Email("other"), "Admin");
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsync($"{Url}/{id}/read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await follower.PutAsync($"{Url}/{id}/read", null)).StatusCode);
        var readAt = (await List(follower)).Items.Single(n => n.Id == id).ReadAt;
        Assert.NotNull(readAt);
        Assert.Equal(HttpStatusCode.NoContent, (await follower.PutAsync($"{Url}/{id}/read", null)).StatusCode);

        page = await List(follower);
        Assert.Equal((2, 1), (page.TotalCount, page.UnreadCount));
        Assert.Equal(readAt, page.Items.Single(n => n.Id == id).ReadAt);
        var unread = await List(follower, "?unreadOnly=true");
        Assert.Equal(1, unread.TotalCount);
        Assert.DoesNotContain(unread.Items, n => n.Id == id);
        Assert.Single((await List(follower, "?page=2&pageSize=1")).Items);
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?pageSize=101")]
    [InlineData("?unreadOnly=maybe")]
    public async Task Invalid_query_returns_bad_request(string query) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await factory.CreateClientAs(Email("reader")).GetAsync(Url + query)).StatusCode);

    [Fact]
    public async Task Missing_token_returns_unauthorized() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Url)).StatusCode);
}
