using System.Net;
using System.Net.Http.Json;
using ChangeGuard.CatalogService.Infrastructure.Persistence;
using ChangeGuard.Testing;

namespace ChangeGuard.CatalogService.IntegrationTests;

public class EventTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private readonly HttpClient _admin = factory.CreateClientAs("Admin");

    private record AssetResponse(Guid Id);

    private static object Body(string name, string ownerTeam = "Sales") => new { name, type = "Table", ownerTeam };

    private async Task<Guid> Create(string name)
    {
        var response = await _admin.PostAsJsonAsync("/api/assets", Body(name));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AssetResponse>())!.Id;
    }

    private Task<OutboxEvent[]> Events(Guid id) => factory.Services.OutboxEventsAsync<CatalogDbContext>(id);

    [Fact]
    public async Task Asset_changes_are_published_with_the_old_and_new_values()
    {
        var id = await Create("events.asset");
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.PutAsJsonAsync($"/api/assets/{id}", Body("events.asset", "Finance"))).StatusCode);
        // Nothing changes, so there is nothing to publish.
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.PutAsJsonAsync($"/api/assets/{id}", Body("events.asset", "Finance"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"/api/assets/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.DeleteAsync($"/api/assets/{id}")).StatusCode);

        var events = await Events(id);
        Assert.Equal(["asset.created", "asset.updated", "asset.deleted"], events.Select(e => e.Type));
        Assert.All(events, e => Assert.Equal("user@example.com", e.ActorName));
        Assert.Equal(("events.asset", "Table", "Sales"), (events[0].Text("name"), events[0].Text("type"), events[0].Text("ownerTeam")));
        Assert.Equal("Finance", events[1].Text("ownerTeam"));
        Assert.Equal("Sales", events[1].Body.GetProperty("previous").GetProperty("ownerTeam").GetString());
        Assert.Equal("events.asset", events[2].Text("name"));
    }

    [Fact]
    public async Task Dependency_changes_are_published_once()
    {
        var table = await Create("events.table");
        var billing = await Create("events.billing");
        var url = $"/api/assets/{billing}/dependencies/{table}";
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await _admin.PutAsync(url, null)).StatusCode);
        }

        // Rejected, because the billing asset still uses the table.
        Assert.Equal(HttpStatusCode.Conflict, (await _admin.DeleteAsync($"/api/assets/{table}")).StatusCode);
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync(url)).StatusCode);
        }

        var events = await Events(table);
        Assert.Equal(["asset.created", "dependency.added", "dependency.removed"], events.Select(e => e.Type));
        Assert.All(events[1..], e => Assert.Equal(
            (billing.ToString(), "events.billing", table.ToString(), "events.table"),
            (e.Text("assetId"), e.Text("assetName"), e.Text("dependsOnId"), e.Text("dependsOnName"))));
    }
}
