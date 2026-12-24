using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

public class StatusForClientsTests(ChangeRequestApiFactory factory) : IClassFixture<ChangeRequestApiFactory>
{
    private const string Path = "/api/change-requests";
    private readonly HttpClient _owner = factory.CreateClientAs("owner@example.com");
    private readonly HttpClient _machine = factory.Identity.SignInClient(factory.CreateClient(), "approvals:read");

    private record Created(Guid Id);

    private async Task<Guid> CreateDraft()
    {
        var response = await _owner.PostAsJsonAsync(Path, new { title = "Drop Fax column", reason = "Nobody uses it" });
        var id = (await response.Content.ReadFromJsonAsync<Created>())!.Id;
        var assetId = factory.Catalog.AddAsset("SalesDb.Customers");
        Assert.Equal(HttpStatusCode.NoContent, (await _owner.PutAsync($"{Path}/{id}/assets/{assetId}", null)).StatusCode);
        return id;
    }

    private async Task Move(Guid id, string action) =>
        Assert.True((await _owner.PostAsync($"{Path}/{id}/{action}", null)).IsSuccessStatusCode);

    private Task<HttpResponseMessage> Status(HttpClient client, Guid id) => client.GetAsync($"{Path}/{id}/status");

    [Fact]
    public async Task Machine_reads_only_the_status_of_a_submitted_request()
    {
        var id = await CreateDraft();
        Assert.Equal(HttpStatusCode.NotFound, (await Status(_machine, id)).StatusCode);

        await Move(id, "submit");
        Assert.Equal("""{"status":"Submitted"}""", await (await Status(_machine, id)).Content.ReadAsStringAsync());

        await Move(id, "cancel");
        Assert.Equal("""{"status":"Cancelled"}""", await (await Status(_machine, id)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Draft_cancelled_before_it_was_submitted_stays_hidden()
    {
        var id = await CreateDraft();
        await Move(id, "cancel");

        Assert.Equal(HttpStatusCode.NotFound, (await Status(_machine, id)).StatusCode);
    }

    [Fact]
    public async Task Status_needs_the_token_of_a_machine_with_the_permission()
    {
        var id = await CreateDraft();
        await Move(id, "submit");

        Assert.Equal(HttpStatusCode.Unauthorized, (await Status(factory.CreateClient(), id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Status(_owner, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Status(factory.Identity.SignInClient(factory.CreateClient()), id)).StatusCode);
    }

    [Fact]
    public async Task Machine_can_do_nothing_else()
    {
        var id = await CreateDraft();
        await Move(id, "submit");

        Assert.Equal(HttpStatusCode.Unauthorized, (await _machine.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _machine.GetAsync($"{Path}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _machine.PostAsJsonAsync(Path, new { title = "A", reason = "B" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _machine.PostAsync($"{Path}/{id}/cancel", null)).StatusCode);
    }
}
