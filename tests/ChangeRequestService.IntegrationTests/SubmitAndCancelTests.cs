using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

public class SubmitAndCancelTests(ChangeRequestApiFactory factory) : IClassFixture<ChangeRequestApiFactory>
{
    private const string Path = "/api/change-requests";

    private record AssetResponse(Guid Id, string Name);
    private record RequestResponse(
        Guid Id, string Title, string Status, DateTimeOffset? SubmittedAt, DateTimeOffset? CancelledAt,
        AssetResponse[] Assets);
    private record PageResponse(RequestResponse[] Items);

    private static object Body(string title = "Drop Fax column") => new { title, reason = "Nobody uses it" };

    private async Task<(Guid Id, Guid AssetId)> CreateDraft(HttpClient owner)
    {
        var response = await owner.PostAsJsonAsync(Path, Body());
        var id = (await response.Content.ReadFromJsonAsync<RequestResponse>())!.Id;
        var assetId = factory.Catalog.AddAsset("SalesDb.Customers");
        Assert.Equal(HttpStatusCode.NoContent, await AddAsset(owner, id, assetId));
        return (id, assetId);
    }

    private static async Task<HttpStatusCode> AddAsset(HttpClient client, Guid id, Guid assetId) =>
        (await client.PutAsync($"{Path}/{id}/assets/{assetId}", null)).StatusCode;

    private static async Task<HttpStatusCode> RemoveAsset(HttpClient client, Guid id, Guid assetId) =>
        (await client.DeleteAsync($"{Path}/{id}/assets/{assetId}")).StatusCode;

    private static async Task<HttpStatusCode> Update(HttpClient client, Guid id) =>
        (await client.PutAsJsonAsync($"{Path}/{id}", Body("Changed"))).StatusCode;

    private static async Task<HttpStatusCode> Submit(HttpClient client, Guid id) =>
        (await client.PostAsync($"{Path}/{id}/submit", null)).StatusCode;

    private static async Task<HttpStatusCode> Cancel(HttpClient client, Guid id) =>
        (await client.PostAsync($"{Path}/{id}/cancel", null)).StatusCode;

    private static async Task<RequestResponse> Get(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<RequestResponse>($"{Path}/{id}"))!;

    private static async Task AssertVisible(HttpClient client, Guid id, bool visible)
    {
        var single = (await client.GetAsync($"{Path}/{id}")).StatusCode;
        var list = (await client.GetFromJsonAsync<PageResponse>($"{Path}?pageSize=100"))!.Items;

        Assert.Equal(visible ? HttpStatusCode.OK : HttpStatusCode.NotFound, single);
        Assert.Equal(visible, list.Any(r => r.Id == id));
    }

    [Fact]
    public async Task Submitted_request_is_visible_to_everyone_and_locked()
    {
        var owner = factory.CreateClientAs("submit@example.com");
        var other = factory.CreateClientAs("submit-other@example.com");
        var (id, assetId) = await CreateDraft(owner);
        await AssertVisible(other, id, visible: false);

        Assert.Equal(HttpStatusCode.NoContent, await Submit(owner, id));

        await AssertVisible(owner, id, visible: true);
        await AssertVisible(other, id, visible: true);
        Assert.Equal(HttpStatusCode.Conflict, await Submit(owner, id));
        Assert.Equal(HttpStatusCode.Conflict, await Update(owner, id));
        Assert.Equal(HttpStatusCode.Conflict, await AddAsset(owner, id, factory.Catalog.AddAsset("Late")));
        Assert.Equal(HttpStatusCode.Conflict, await RemoveAsset(owner, id, assetId));
        var request = await Get(other, id);
        Assert.Equal(("Submitted", "Drop Fax column"), (request.Status, request.Title));
        Assert.Equal(assetId, Assert.Single(request.Assets).Id);
        Assert.NotNull(request.SubmittedAt);
        Assert.Null(request.CancelledAt);
    }

    [Fact]
    public async Task Request_without_assets_cannot_be_submitted()
    {
        var owner = factory.CreateClientAs("empty@example.com");
        var (id, assetId) = await CreateDraft(owner);
        Assert.Equal(HttpStatusCode.NoContent, await RemoveAsset(owner, id, assetId));

        Assert.Equal(HttpStatusCode.Conflict, await Submit(owner, id));
        Assert.Equal("Draft", (await Get(owner, id)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancelled_request_stays_visible_only_if_it_was_submitted(bool submitFirst)
    {
        var owner = factory.CreateClientAs("cancel@example.com");
        var other = factory.CreateClientAs("cancel-other@example.com");
        var (id, assetId) = await CreateDraft(owner);
        if (submitFirst)
        {
            Assert.Equal(HttpStatusCode.NoContent, await Submit(owner, id));
        }

        Assert.Equal(HttpStatusCode.NoContent, await Cancel(owner, id));

        await AssertVisible(owner, id, visible: true);
        await AssertVisible(other, id, visible: submitFirst);
        Assert.Equal(HttpStatusCode.Conflict, await Cancel(owner, id));
        Assert.Equal(HttpStatusCode.Conflict, await Submit(owner, id));
        Assert.Equal(HttpStatusCode.Conflict, await Update(owner, id));
        Assert.Equal(HttpStatusCode.Conflict, await RemoveAsset(owner, id, assetId));
        var request = await Get(owner, id);
        Assert.Equal("Cancelled", request.Status);
        Assert.NotNull(request.CancelledAt);
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Admin")]
    public async Task Only_the_owner_can_change_a_request(string role)
    {
        var owner = factory.CreateClientAs("only-owner@example.com");
        var other = factory.CreateClientAs($"only-{role}@example.com", role);
        var (id, assetId) = await CreateDraft(owner);

        Assert.Equal(HttpStatusCode.NotFound, await Submit(other, id));
        Assert.Equal(HttpStatusCode.NotFound, await Cancel(other, id));
        Assert.Equal(HttpStatusCode.NoContent, await Submit(owner, id));

        Assert.Equal(HttpStatusCode.Forbidden, await Submit(other, id));
        Assert.Equal(HttpStatusCode.Forbidden, await Cancel(other, id));
        Assert.Equal(HttpStatusCode.Forbidden, await Update(other, id));
        Assert.Equal(HttpStatusCode.Forbidden, await AddAsset(other, id, assetId));
        Assert.Equal(HttpStatusCode.Forbidden, await RemoveAsset(other, id, assetId));
        Assert.Equal(HttpStatusCode.Unauthorized, await Submit(factory.CreateClient(), id));
        Assert.Equal(HttpStatusCode.Unauthorized, await Cancel(factory.CreateClient(), id));
        Assert.Equal("Submitted", (await Get(owner, id)).Status);
    }

    [Fact]
    public async Task Asset_added_while_the_request_is_being_submitted_is_rejected()
    {
        var owner = factory.CreateClientAs("race@example.com");
        var (id, assetId) = await CreateDraft(owner);

        // The draft is submitted after it was read for the change, but before the change is saved.
        var lateAsset = factory.Catalog.AddBroken(async _ =>
        {
            Assert.Equal(HttpStatusCode.NoContent, await Submit(owner, id));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { id = Guid.NewGuid(), name = "Late", type = "Table" })
            };
        });

        Assert.Equal(HttpStatusCode.Conflict, await AddAsset(owner, id, lateAsset));
        var request = await Get(owner, id);
        Assert.Equal("Submitted", request.Status);
        Assert.Equal(assetId, Assert.Single(request.Assets).Id);
    }
}
