using System.Net;
using System.Net.Http.Json;
using ChangeGuard.ChangeRequestService.Infrastructure.Persistence;
using ChangeGuard.Testing;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

public class ColumnChangeTests(ChangeRequestApiFactory factory) : IClassFixture<ChangeRequestApiFactory>
{
    private const string Path = "/api/change-requests";
    private readonly HttpClient _owner = factory.CreateClientAs("columns@example.com");

    private record ColumnChange(string Name, string DataType, string Kind, string? NewValue);
    private record AssetResponse(Guid Id, ColumnChange[] ColumnChanges);
    private record RequestResponse(Guid Id, AssetResponse[] Assets);

    private async Task<Guid> CreateDraft(Guid table)
    {
        var response = await _owner.PostAsJsonAsync(Path, new { title = "Drop Fax column", reason = "Nobody uses it" });
        var id = (await response.Content.ReadFromJsonAsync<RequestResponse>())!.Id;
        Assert.Equal(HttpStatusCode.NoContent, (await _owner.PutAsync($"{Path}/{id}/assets/{table}", null)).StatusCode);
        return id;
    }

    private async Task<HttpStatusCode> Save(Guid id, Guid table, params object?[] changes) =>
        (await _owner.PutAsJsonAsync($"{Path}/{id}/assets/{table}/column-changes", new { changes })).StatusCode;

    private async Task<ColumnChange[]> Changes(Guid id) =>
        (await _owner.GetFromJsonAsync<RequestResponse>($"{Path}/{id}"))!.Assets.Single().ColumnChanges;

    [Fact]
    public async Task Owner_replaces_the_changed_columns_as_a_whole()
    {
        var table = factory.Catalog.AddTable("Customers", "Id", "Email", "Fax", "Total");
        var id = await CreateDraft(table);
        Assert.Empty(await Changes(id));

        Assert.Equal(HttpStatusCode.NoContent, await Save(id, table,
            new { name = "Fax", kind = "Delete" },
            new { name = "Email", kind = "Rename", newValue = " EmailAddress " },
            new { name = "Total", kind = "ChangeType", newValue = "numeric(10,2)" }));
        Assert.Equal(
            [
                new("Fax", "text", "Delete", null),
                new("Email", "text", "Rename", "EmailAddress"),
                new("Total", "text", "ChangeType", "numeric(10,2)")
            ],
            await Changes(id));

        Assert.Equal(HttpStatusCode.NoContent, await Save(id, table, new { name = "Fax", kind = "Delete" }));
        Assert.Equal(["Fax"], (await Changes(id)).Select(c => c.Name));
        // Then the table as a whole changes, as before.
        Assert.Equal(HttpStatusCode.NoContent, await Save(id, table));
        Assert.Empty(await Changes(id));
    }

    [Fact]
    public async Task Names_can_be_exchanged_and_reused()
    {
        var table = factory.Catalog.AddTable("Exchange", "A", "B", "C", "D");
        var id = await CreateDraft(table);

        Assert.Equal(HttpStatusCode.NoContent, await Save(id, table,
            new { name = "A", kind = "Rename", newValue = "B" },
            new { name = "B", kind = "Rename", newValue = "A" },
            new { name = "C", kind = "Delete" },
            new { name = "D", kind = "Rename", newValue = "C" }));
    }

    public static TheoryData<object?[]> Impossible => new()
    {
        new object?[] { null },
        new object?[] { new { name = "Email" } },
        new object?[] { new { name = "Email", kind = "Lost" } },
        new object?[] { new { name = "email", kind = "Delete" } },
        new object?[] { new { name = "Email", kind = "Delete" }, new { name = "Email", kind = "Rename", newValue = "Mail" } },
        new object?[] { new { name = "Email", kind = "Rename" } },
        new object?[] { new { name = "Email", kind = "Rename", newValue = " " } },
        new object?[] { new { name = "Email", kind = "Rename", newValue = "Email" } },
        new object?[] { new { name = "Email", kind = "Rename", newValue = "Id" } },
        new object?[] { new { name = "Email", kind = "Rename", newValue = new string('x', 64) } },
        new object?[] { new { name = "Email", kind = "Rename", newValue = "X" }, new { name = "Id", kind = "Rename", newValue = "X" } },
        new object?[] { new { name = "Email", kind = "ChangeType", newValue = "text" } }
    };

    [Theory]
    [MemberData(nameof(Impossible), DisableDiscoveryEnumeration = true)]
    public async Task Impossible_changes_return_bad_request(object?[] changes)
    {
        var table = factory.Catalog.AddTable("Impossible", "Id", "Email");
        var id = await CreateDraft(table);

        Assert.Equal(HttpStatusCode.BadRequest, await Save(id, table, changes));
        Assert.Empty(await Changes(id));
    }

    [Fact]
    public async Task Only_the_owner_changes_a_draft_and_only_its_own_assets()
    {
        var table = factory.Catalog.AddTable("Rights", "Fax");
        var id = await CreateDraft(table);
        var fax = new { name = "Fax", kind = "Delete" };
        var url = $"{Path}/{id}/assets/{table}/column-changes";
        var stranger = factory.CreateClientAs("stranger@example.com", "Admin");

        Assert.Equal(HttpStatusCode.NotFound, await Save(id, factory.Catalog.AddTable("Other", "Fax"), fax));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsJsonAsync(url, new { changes = new[] { fax } })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PutAsJsonAsync(url, new { changes = new[] { fax } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, await Save(id, table, fax));

        Assert.Equal(HttpStatusCode.NoContent, (await _owner.PostAsync($"{Path}/{id}/submit", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, await Save(id, table));
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PutAsJsonAsync(url, new { changes = new[] { fax } })).StatusCode);
        Assert.Single(await Changes(id));

        // The audit log also says which columns were meant.
        var published = Assert.Single(await factory.Services.OutboxEventsAsync<ChangeRequestDbContext>(id));
        var change = Assert.Single(published.Body.GetProperty("assets")[0].GetProperty("columnChanges").EnumerateArray());
        Assert.Equal(("Fax", "Delete"), (change.GetProperty("name").GetString(), change.GetProperty("kind").GetString()));
    }

    [Fact]
    public async Task Unavailable_catalog_returns_service_unavailable()
    {
        var table = factory.Catalog.AddTable("Broken", "Fax");
        var id = await CreateDraft(table);
        factory.Catalog.BreakColumns(table);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, await Save(id, table, new { name = "Fax", kind = "Delete" }));
    }
}
