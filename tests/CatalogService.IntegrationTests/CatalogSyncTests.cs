using System.Net;
using System.Net.Http.Json;
using System.Text;
using ChangeGuard.CatalogService.Infrastructure.Persistence;
using ChangeGuard.Testing;
using Microsoft.IdentityModel.JsonWebTokens;

namespace ChangeGuard.CatalogService.IntegrationTests;

public class CatalogSyncTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private const string Url = "/api/catalog-sync";
    private readonly HttpClient _admin = factory.CreateClientAs("Admin");
    private readonly HttpClient _machine = NewMachine(factory);

    // Each test uses its own names, because the tests share one database.
    private readonly string _test = Guid.NewGuid().ToString("N");

    private record Reference(string Type, string Name);
    private record SyncResponse(Guid AssetId, int Added, int Removed, Reference[] Missing);
    private record Asset(Guid Id, string Name, string Type, string OwnerTeam, Guid? ManagedByClientId);

    private static HttpClient NewMachine(CatalogApiFactory factory, params string[] permissions) =>
        factory.Identity.SignInClient(
            factory.CreateClient(), permissions.Length == 0 ? ["catalog:sync"] : permissions);

    private static Guid IdOf(HttpClient machine) =>
        Guid.Parse(new JsonWebToken(machine.DefaultRequestHeaders.Authorization!.Parameter).Subject);

    private string Name(string name) => $"{name} {_test}";

    private Reference Table(string name) => new("Table", Name(name));

    private Task<HttpResponseMessage> Send(HttpClient client, string name, params Reference[] uses) =>
        client.PutAsJsonAsync(Url, new { name = Name(name), type = "Service", ownerTeam = "Billing", uses });

    private async Task<SyncResponse> Sync(string name, params Reference[] uses)
    {
        var response = await Send(_machine, name, uses);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SyncResponse>())!;
    }

    private async Task<Guid> CreateByHand(string name, string type = "Table")
    {
        var response = await _admin.PostAsJsonAsync("/api/assets", new { name = Name(name), type, ownerTeam = "Sales" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Asset>())!.Id;
    }

    private async Task<Asset> Get(Guid id) => (await _admin.GetFromJsonAsync<Asset>($"/api/assets/{id}"))!;

    private async Task<Guid[]> DependenciesOf(Guid id) =>
        [.. (await _admin.GetFromJsonAsync<Asset[]>($"/api/assets/{id}/dependencies"))!.Select(a => a.Id)];

    private async Task AssertAdmin(HttpStatusCode expected, HttpMethod method, string url) =>
        Assert.Equal(expected, (await _admin.SendAsync(new HttpRequestMessage(method, url))).StatusCode);

    [Fact]
    public async Task First_sync_creates_the_asset_with_its_dependencies()
    {
        var customers = await CreateByHand("Customers");
        var orders = await CreateByHand("Orders");

        // Names are compared as everywhere in the catalog: without case and outer spaces.
        var result = await Sync("Billing", new Reference("Table", $" {Name("Customers").ToUpperInvariant()} "), Table("Orders"));

        Assert.Equal((2, 0), (result.Added, result.Removed));
        Assert.Empty(result.Missing);
        var asset = await Get(result.AssetId);
        Assert.Equal((Name("Billing"), "Service", "Billing", IdOf(_machine)), (asset.Name, asset.Type, asset.OwnerTeam, asset.ManagedByClientId));
        Assert.Equivalent(new[] { customers, orders }, await DependenciesOf(result.AssetId), strict: true);
    }

    [Fact]
    public async Task Repeated_sync_changes_nothing()
    {
        await CreateByHand("Customers");
        var first = await Sync("Billing", Table("Customers"), Table("Customers"));
        var before = await factory.Services.OutboxEventsAsync<CatalogDbContext>(first.AssetId);

        var second = await Sync("Billing", Table("Customers"));

        Assert.Equal((first.AssetId, 0, 0), (second.AssetId, second.Added, second.Removed));
        Assert.Equal(before.Length, (await factory.Services.OutboxEventsAsync<CatalogDbContext>(first.AssetId)).Length);
    }

    [Fact]
    public async Task Sync_updates_the_asset_and_removes_what_is_no_longer_listed()
    {
        await CreateByHand("Customers");
        var orders = await CreateByHand("Orders");
        var id = (await Sync("Billing", Table("Customers"))).AssetId;

        var response = await _machine.PutAsJsonAsync(
            Url, new { name = Name("Billing"), type = "Service", ownerTeam = "Finance", uses = new[] { Table("Orders") } });

        var result = (await response.Content.ReadFromJsonAsync<SyncResponse>())!;
        Assert.Equal((id, 1, 1), (result.AssetId, result.Added, result.Removed));
        Assert.Equal("Finance", (await Get(id)).OwnerTeam);
        Assert.Equal([orders], await DependenciesOf(id));
        var events = await factory.Services.OutboxEventsAsync<CatalogDbContext>(id);
        Assert.Equal(
            ["asset.created", "asset.updated", "dependency.added", "dependency.added", "dependency.removed"],
            events.Select(e => e.Type).Order());
        Assert.All(events, e => Assert.Equal("test-ci", e.ActorName));
        Assert.All(events, e => Assert.Equal(IdOf(_machine), e.Body.GetProperty("actor").GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task Missing_assets_are_reported_and_the_known_ones_are_saved()
    {
        var customers = await CreateByHand("Customers");

        // The type belongs to the name: there is a table with this name, but no queue.
        var result = await Sync("Billing", Table("Customers"), Table("Payments"), new Reference("Queue", Name("Customers")));

        Assert.Equal([Table("Payments"), new Reference("Queue", Name("Customers"))], result.Missing);
        Assert.Equal([customers], await DependenciesOf(result.AssetId));

        var payments = await CreateByHand("Payments");
        result = await Sync("Billing", Table("Customers"), Table("Payments"));
        Assert.Empty(result.Missing);
        Assert.Contains(payments, await DependenciesOf(result.AssetId));
    }

    [Fact]
    public async Task Nothing_is_removed_while_a_listed_asset_is_missing()
    {
        // An asset that was renamed in the catalog looks like a missing one. Its dependents must not be forgotten.
        var customers = await CreateByHand("Customers");
        var id = (await Sync("Billing", Table("Customers"))).AssetId;
        var renamed = new { name = Name("Clients"), type = "Table", ownerTeam = "Sales" };
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.PutAsJsonAsync($"/api/assets/{customers}", renamed)).StatusCode);

        var result = await Sync("Billing", Table("Customers"));

        Assert.Equal([Table("Customers")], result.Missing);
        Assert.Equal(0, result.Removed);
        Assert.Equal([customers], await DependenciesOf(id));
    }

    [Fact]
    public async Task Dependencies_added_by_hand_stay()
    {
        var byHand = await CreateByHand("Customers");
        var confirmed = await CreateByHand("Orders");
        var id = (await Sync("Billing", Table("Orders"))).AssetId;
        await AssertAdmin(HttpStatusCode.NoContent, HttpMethod.Put, $"/api/assets/{id}/dependencies/{byHand}");
        // The admin also vouches for one that the machine declared.
        await AssertAdmin(HttpStatusCode.NoContent, HttpMethod.Put, $"/api/assets/{id}/dependencies/{confirmed}");

        await Sync("Billing", Table("Customers"));
        var result = await Sync("Billing");

        Assert.Equal(0, result.Removed);
        Assert.Equivalent(new[] { byHand, confirmed }, await DependenciesOf(id), strict: true);
    }

    [Fact]
    public async Task Machine_cannot_change_the_asset_of_another_machine_or_of_an_admin()
    {
        var byHand = await CreateByHand("Manual", "Service");
        await Sync("Billing");

        Assert.Equal(HttpStatusCode.Conflict, (await Send(_machine, "Manual")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(NewMachine(factory), "Billing")).StatusCode);
        Assert.Equal("Sales", (await Get(byHand)).OwnerTeam);
    }

    [Fact]
    public async Task Admin_hands_an_asset_over_and_takes_it_back()
    {
        var id = await CreateByHand("Manual", "Service");
        var url = $"/api/assets/{id}/client";

        await AssertAdmin(HttpStatusCode.NoContent, HttpMethod.Put, $"{url}/{IdOf(_machine)}");
        await AssertAdmin(HttpStatusCode.NoContent, HttpMethod.Put, $"{url}/{IdOf(_machine)}");
        Assert.Equal(id, (await Sync("Manual")).AssetId);

        await AssertAdmin(HttpStatusCode.NoContent, HttpMethod.Delete, url);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(_machine, "Manual")).StatusCode);

        var changes = (await factory.Services.OutboxEventsAsync<CatalogDbContext>(id))
            .Where(e => e.Type == "asset.client-changed").ToArray();
        Assert.Equal([IdOf(_machine).ToString(), null], changes.Select(e => e.Text("clientId")));
        await AssertAdmin(HttpStatusCode.NotFound, HttpMethod.Put, $"/api/assets/{Guid.NewGuid()}/client/{Guid.NewGuid()}");
        await AssertAdmin(HttpStatusCode.NotFound, HttpMethod.Delete, $"/api/assets/{Guid.NewGuid()}/client");
        var user = factory.CreateClientAs("User");
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PutAsync($"{url}/{Guid.NewGuid()}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.DeleteAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Simultaneous_syncs_leave_a_complete_result()
    {
        await CreateByHand("Customers");
        await CreateByHand("Orders");

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            Send(_machine, "Billing", Table(i % 2 == 0 ? "Customers" : "Orders"))));

        // Creating the asset can collide; the caller then tries again.
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        var id = (await Sync("Billing", Table("Customers"))).AssetId;
        Assert.Single(await DependenciesOf(id));
    }

    [Theory]
    [InlineData("Queue")]
    [InlineData("ExternalApi")]
    [InlineData("Application")]
    [InlineData("File")]
    public async Task New_types_can_be_used(string type) =>
        Assert.Equal(type, (await Get(await CreateByHand("New", type))).Type);

    [Fact]
    public async Task Sync_needs_the_token_of_a_machine_with_the_permission()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(factory.CreateClient(), "Billing")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(_admin, "Billing")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(NewMachine(factory, "approvals:read"), "Billing")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _machine.GetAsync("/api/assets")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await _machine.PostAsJsonAsync("/api/assets", new { name = "A", type = "Table", ownerTeam = "B" })).StatusCode);
    }

    [Theory]
    [InlineData("""{ "type": "Service", "ownerTeam": "B", "uses": [] }""")]
    [InlineData("""{ "name": "A", "ownerTeam": "B", "uses": [] }""")]
    [InlineData("""{ "name": "A", "type": "Service", "uses": [] }""")]
    // Without the list, every dependency would be removed by mistake.
    [InlineData("""{ "name": "A", "type": "Service", "ownerTeam": "B" }""")]
    [InlineData("""{ "name": "A", "type": "Service", "ownerTeam": "B", "uses": [null] }""")]
    [InlineData("""{ "name": "A", "type": "Service", "ownerTeam": "B", "uses": [{ "type": "Table" }] }""")]
    [InlineData("""{ "name": "A", "type": "Service", "ownerTeam": "B", "uses": [{ "name": "C" }] }""")]
    [InlineData("""{ "name": "A", "type": "Service", "ownerTeam": "B", "uses": [{ "type": "Spaceship", "name": "C" }] }""")]
    [InlineData("""{ "name": "A", "type": "Service", "ownerTeam": "B", "uses": [{ "type": "Service", "name": " a " }] }""")]
    public async Task Invalid_request_returns_bad_request(string body) =>
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await _machine.PutAsync(Url, new StringContent(body, Encoding.UTF8, "application/json"))).StatusCode);
}
