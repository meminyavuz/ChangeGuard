using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

public class ListFilterTests(ChangeRequestApiFactory factory) : IClassFixture<ChangeRequestApiFactory>
{
    private const string Path = "/api/change-requests";

    private record RequestResponse(Guid Id, string Title);
    private record PageResponse(RequestResponse[] Items, int TotalCount);

    private static async Task<RequestResponse> Create(HttpClient client, string title)
    {
        var response = await client.PostAsJsonAsync(Path, new { title, reason = "Nobody uses it" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RequestResponse>())!;
    }

    [Fact]
    public async Task List_can_be_filtered()
    {
        var owner = factory.CreateClientAs("filter@example.com");
        var other = factory.CreateClientAs("filter-other@example.com");
        var fax = await Create(owner, "İptal: Fax column");
        var percent = await Create(owner, "100%_done");
        var hidden = await Create(other, "Fax of someone else");
        var cancelled = await Create(other, "Submitted fax");
        await other.PutAsync($"{Path}/{cancelled.Id}/assets/{factory.Catalog.AddAsset("Fax")}", null);
        (await other.PostAsync($"{Path}/{cancelled.Id}/submit", null)).EnsureSuccessStatusCode();
        (await other.PostAsync($"{Path}/{cancelled.Id}/cancel", null)).EnsureSuccessStatusCode();

        async Task<string[]> Titles(string query)
        {
            var page = (await owner.GetFromJsonAsync<PageResponse>($"{Path}?{query}"))!;
            Assert.Equal(page.Items.Length, page.TotalCount);
            return [.. page.Items.Select(d => d.Title)];
        }

        Assert.Equal(["Submitted fax", "İptal: Fax column"], await Titles("search=%20FAX%20"));
        // These characters have a meaning in SQL patterns, but not here.
        Assert.Equal(["100%_done"], await Titles("search=%25_"));
        Assert.Empty(await Titles("search=%5C"));
        Assert.Equal(["100%_done", "İptal: Fax column"], await Titles("mine=true"));
        Assert.Equal(["Submitted fax"], await Titles("status=Cancelled&search=fax"));
        Assert.Equal(["İptal: Fax column"], await Titles($"id={fax.Id}&id={hidden.Id}"));
        Assert.Equal(["100%_done"], await Titles($"id={fax.Id}&id={percent.Id}&search=done&status=Draft"));
        var tooMany = string.Join('&', Enumerable.Range(0, 101).Select(_ => $"id={Guid.NewGuid()}"));
        foreach (var query in new[] { "status=Lost", $"search={new string('a', 201)}", tooMany })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync($"{Path}?{query}")).StatusCode);
        }
    }
}
