using System.Net;
using System.Net.Http.Json;
using ChangeGuard.Testing;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

public class DraftTests(ChangeRequestApiFactory factory) : IClassFixture<ChangeRequestApiFactory>
{
    private const string Path = "/api/change-requests";

    private record DraftResponse(
        Guid Id, string Title, string Reason, Guid OwnerId, string OwnerEmail, string Status,
        DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

    private record PageResponse(DraftResponse[] Items, int Page, int PageSize, int TotalCount);

    private static object Body(string? title = "Drop Fax column", string? reason = "Nobody uses it") =>
        new { title, reason };

    private static async Task<DraftResponse> Create(HttpClient client, string title = "Drop Fax column")
    {
        var response = await client.PostAsJsonAsync(Path, Body(title));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DraftResponse>())!;
    }

    [Fact]
    public async Task Any_user_can_create_and_read_a_draft()
    {
        var owner = factory.CreateClientAs("create@example.com");

        var response = await owner.PostAsJsonAsync(Path, Body("  Drop Fax column  ", "  Nobody uses it  "));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var draft = (await owner.GetFromJsonAsync<DraftResponse>(response.Headers.Location))!;
        Assert.Equal("Drop Fax column", draft.Title);
        Assert.Equal("Nobody uses it", draft.Reason);
        Assert.Equal("Draft", draft.Status);
        Assert.Equal(TestIdentity.UserId("create@example.com"), draft.OwnerId);
        Assert.Equal("create@example.com", draft.OwnerEmail);
        Assert.Equal(draft.CreatedAt, draft.UpdatedAt);
        Assert.InRange(draft.CreatedAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task Owner_in_the_request_body_is_ignored()
    {
        var response = await factory.CreateClientAs("real@example.com").PostAsJsonAsync(Path, new
        {
            title = "Title",
            reason = "Reason",
            ownerId = Guid.NewGuid(),
            ownerEmail = "fake@example.com",
            status = "Submitted"
        });

        var draft = (await response.Content.ReadFromJsonAsync<DraftResponse>())!;
        Assert.Equal(TestIdentity.UserId("real@example.com"), draft.OwnerId);
        Assert.Equal("real@example.com", draft.OwnerEmail);
        Assert.Equal("Draft", draft.Status);
    }

    [Fact]
    public async Task Owner_can_update_a_draft()
    {
        var owner = factory.CreateClientAs("update@example.com");
        var draft = await Create(owner);

        var response = await owner.PutAsJsonAsync($"{Path}/{draft.Id}", Body("New title", "New reason"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var updated = (await owner.GetFromJsonAsync<DraftResponse>($"{Path}/{draft.Id}"))!;
        Assert.Equal(("New title", "New reason"), (updated.Title, updated.Reason));
        Assert.True(updated.UpdatedAt > updated.CreatedAt);
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Admin")]
    public async Task Draft_is_hidden_from_everyone_else(string role)
    {
        var owner = factory.CreateClientAs($"hidden-from-{role}@example.com");
        var other = factory.CreateClientAs($"other-{role}@example.com", role);
        var draft = await Create(owner);

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Path}/{draft.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"{Path}/{draft.Id}", Body("Stolen"))).StatusCode);
        Assert.Empty((await other.GetFromJsonAsync<PageResponse>(Path))!.Items);
        Assert.Equal("Drop Fax column", (await owner.GetFromJsonAsync<DraftResponse>($"{Path}/{draft.Id}"))!.Title);
    }

    [Fact]
    public async Task List_is_paged_with_the_newest_first()
    {
        var owner = factory.CreateClientAs("list@example.com");
        foreach (var title in new[] { "first", "second", "third" })
        {
            await Create(owner, title);
        }

        var all = (await owner.GetFromJsonAsync<PageResponse>(Path))!;
        var secondPage = (await owner.GetFromJsonAsync<PageResponse>($"{Path}?page=2&pageSize=2"))!;

        Assert.Equal(["third", "second", "first"], all.Items.Select(d => d.Title));
        Assert.Equal((1, 20, 3), (all.Page, all.PageSize, all.TotalCount));
        Assert.Equal(["first"], secondPage.Items.Select(d => d.Title));
        Assert.Equal((2, 2, 3), (secondPage.Page, secondPage.PageSize, secondPage.TotalCount));
    }

    public static TheoryData<string?, string?> InvalidDrafts => new()
    {
        { null, "Reason" },
        { "   ", "Reason" },
        { new string('a', 201), "Reason" },
        { "Title", null },
        { "Title", "   " },
        { "Title", new string('a', 2001) }
    };

    [Theory]
    [MemberData(nameof(InvalidDrafts))]
    public async Task Invalid_draft_returns_bad_request(string? title, string? reason)
    {
        var owner = factory.CreateClientAs("invalid@example.com");
        var draft = await Create(owner);

        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(Path, Body(title, reason))).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await owner.PutAsJsonAsync($"{Path}/{draft.Id}", Body(title, reason))).StatusCode);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    public async Task Invalid_list_query_returns_bad_request(string query) =>
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await factory.CreateClientAs("query@example.com").GetAsync($"{Path}?{query}")).StatusCode);

    [Fact]
    public async Task Missing_token_returns_unauthorized()
    {
        var anonymous = factory.CreateClient();
        var url = $"{Path}/{Guid.NewGuid()}";

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(Path, Body())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(url, Body())).StatusCode);
    }
}
