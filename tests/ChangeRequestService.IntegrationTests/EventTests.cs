using System.Net;
using System.Net.Http.Json;
using ChangeGuard.ChangeRequestService.Infrastructure.Persistence;
using ChangeGuard.Testing;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

public class EventTests(ChangeRequestApiFactory factory) : IClassFixture<ChangeRequestApiFactory>
{
    private const string Path = "/api/change-requests";
    private readonly HttpClient _owner = factory.CreateClientAs("owner@example.com");

    private record RequestResponse(Guid Id);

    private async Task<Guid> CreateDraft()
    {
        var response = await _owner.PostAsJsonAsync(Path, new { title = "Drop Fax column", reason = "Nobody uses it" });
        var id = (await response.Content.ReadFromJsonAsync<RequestResponse>())!.Id;
        var assetId = factory.Catalog.AddAsset("SalesDb.Customers");
        Assert.Equal(HttpStatusCode.NoContent, (await _owner.PutAsync($"{Path}/{id}/assets/{assetId}", null)).StatusCode);
        return id;
    }

    private async Task<HttpStatusCode> Post(Guid id, string action) =>
        (await _owner.PostAsync($"{Path}/{id}/{action}", null)).StatusCode;

    private Task<OutboxEvent[]> Events(Guid id) => factory.Services.OutboxEventsAsync<ChangeRequestDbContext>(id);

    [Fact]
    public async Task Submitting_and_cancelling_are_published_once()
    {
        var id = await CreateDraft();
        Assert.Equal(HttpStatusCode.NoContent, await Post(id, "submit"));
        Assert.Equal(HttpStatusCode.Conflict, await Post(id, "submit"));
        Assert.Equal(HttpStatusCode.NoContent, await Post(id, "cancel"));
        Assert.Equal(HttpStatusCode.Conflict, await Post(id, "cancel"));

        var events = await Events(id);
        Assert.Equal(["change-request.submitted", "change-request.cancelled"], events.Select(e => e.Type));
        Assert.All(events, e => Assert.Equal(("owner@example.com", "Drop Fax column"), (e.ActorName, e.Text("title"))));
        var asset = Assert.Single(events[0].Body.GetProperty("assets").EnumerateArray());
        Assert.Equal("SalesDb.Customers", asset.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Cancelled_draft_stays_private()
    {
        var id = await CreateDraft();
        Assert.Equal(HttpStatusCode.NoContent, await Post(id, "cancel"));

        Assert.Empty(await Events(id));
    }
}
