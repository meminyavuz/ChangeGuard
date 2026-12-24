using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChangeGuard.Testing;

namespace ChangeGuard.AuditService.IntegrationTests;

public class MessagingApiFactory : AuditApiFactory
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

public class AuditTests(MessagingApiFactory factory) : IClassFixture<MessagingApiFactory>
{
    private const string Url = "/api/audit-entries";
    private readonly HttpClient _admin = factory.CreateClientAs("admin@example.com", "Admin");

    private record Entry(Guid Id, string Type, Guid? ActorId, string ActorName, DateTimeOffset OccurredAt, JsonElement Details);
    private record PageResponse(Entry[] Items, int Page, int PageSize, int TotalCount);

    // Each test uses its own actor, because the tests share one database.
    private readonly Guid _actorId = Guid.NewGuid();

    private object Body(string note = "") =>
        new { note, actor = new { id = _actorId, name = "ayse@example.com" } };

    private async Task<PageResponse> List(string query) =>
        (await _admin.GetFromJsonAsync<PageResponse>(Url + query))!;

    private async Task<PageResponse> WaitFor(string query, int count)
    {
        for (var i = 0; i < 200; i++)
        {
            var page = await List(query);
            if (page.TotalCount >= count)
            {
                return page;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"Fewer than {count} entries arrived.");
    }

    [Fact]
    public async Task Every_event_is_stored_with_its_actor_time_and_details()
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var time = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

        await factory.Broker.PublishAsync("asset.deleted", Body("first"), first, time);
        await factory.Broker.PublishAsync("asset.deleted", Body("first"), first, time);
        // A type that no service sends today is stored too.
        await factory.Broker.PublishAsync("something.new", Body("second"), second, time.AddMinutes(1));

        await WaitFor($"?actorId={_actorId}", 2);
        var page = await List($"?actorId={_actorId}");
        Assert.Equal([second, first], page.Items.Select(e => e.Id));
        var entry = page.Items[1];
        Assert.Equal(("asset.deleted", _actorId, "ayse@example.com", time), (entry.Type, entry.ActorId, entry.ActorName, entry.OccurredAt));
        Assert.Equal("first", entry.Details.GetProperty("note").GetString());
        Assert.False(entry.Details.TryGetProperty("actor", out _));
    }

    [Fact]
    public async Task System_actions_have_no_actor_id()
    {
        var id = Guid.NewGuid();
        await factory.Broker.PublishAsync("role.granted", new { actor = new { id = (Guid?)null, name = "system" } }, id);

        await WaitFor("?type=role.granted", 1);
        var entry = (await List("?type=role.granted")).Items.Single(e => e.Id == id);
        Assert.Equal((null, "system"), (entry.ActorId, entry.ActorName));
    }

    [Fact]
    public async Task Entries_can_be_filtered_and_paged()
    {
        var time = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        for (var day = 0; day < 3; day++)
        {
            await factory.Broker.PublishAsync(day == 1 ? "asset.updated" : "asset.created", Body($"{day}"), null, time.AddDays(day));
        }

        var mine = $"?actorId={_actorId}";
        await WaitFor(mine, 3);
        async Task<string[]> Notes(string query) =>
            (await List(mine + query)).Items.Select(e => e.Details.GetProperty("note").GetString()!).ToArray();

        Assert.Equal(["2", "1", "0"], await Notes(""));
        Assert.Equal(["1"], await Notes("&type=asset.updated"));
        // The start is included, the end is not.
        Assert.Equal(["1"], await Notes("&from=2026-11-02T00:00:00Z&to=2026-11-03T00:00:00Z"));
        Assert.Equal(["1"], await Notes("&from=2026-11-02T03:00:00%2B03:00&to=2026-11-03T03:00:00%2B03:00"));
        Assert.Equal(["0"], await Notes("&page=2&pageSize=2"));
    }

    [Fact]
    public async Task Event_without_an_actor_is_set_aside()
    {
        await using var connection = await factory.Broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();

        await factory.Broker.PublishAsync("asset.created", new { note = "nobody" });
        await factory.Broker.PublishAsync("asset.created", "[1]");
        await factory.Broker.PublishAsync("asset.created", "{ not json");
        await factory.Broker.PublishAsync("asset.created", Body());

        await WaitFor($"?actorId={_actorId}", 1);
        Assert.Equal(3u, await channel.MessageCountAsync("audit-service.dead"));
    }

    [Fact]
    public async Task Only_admins_can_read_and_nobody_can_change()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Url)).StatusCode);
        foreach (var role in new[] { "User", "Approver" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await factory.CreateClientAs("someone@example.com", role).GetAsync(Url)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await _admin.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await _admin.DeleteAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await _admin.PostAsJsonAsync(Url, Body())).StatusCode);
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?pageSize=101")]
    [InlineData("?actorId=someone")]
    [InlineData("?from=yesterday")]
    public async Task Invalid_query_returns_bad_request(string query) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.GetAsync(Url + query)).StatusCode);
}
