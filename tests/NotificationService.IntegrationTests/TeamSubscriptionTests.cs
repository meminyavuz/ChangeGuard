using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.NotificationService.IntegrationTests;

public class TeamSubscriptionTests(NotificationApiFactory factory) : IClassFixture<NotificationApiFactory>
{
    private const string Url = "/api/team-subscriptions";

    private record Subscription(Guid Id, string Team);

    private static async Task<Subscription> Follow(HttpClient client, string team)
    {
        var response = await client.PostAsJsonAsync(Url, new { team });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Subscription>())!;
    }

    private static async Task<Subscription[]> List(HttpClient client) =>
        (await client.GetFromJsonAsync<Subscription[]>(Url))!;

    [Fact]
    public async Task Followed_teams_are_listed_by_name()
    {
        var client = factory.CreateClientAs("list@example.com");
        Assert.Empty(await List(client));

        var sales = await Follow(client, "  Sales / EMEA  ");
        var finance = await Follow(client, "finance");

        Assert.Equal("Sales / EMEA", sales.Team);
        Assert.Equal([finance, sales], await List(client));
    }

    [Fact]
    public async Task Same_team_cannot_be_followed_twice()
    {
        var client = factory.CreateClientAs("twice@example.com");
        await Follow(client, "Sales");

        var response = await client.PostAsJsonAsync(Url, new { team = " SALES " });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Single(await List(client));
        await Follow(factory.CreateClientAs("someone-else@example.com"), "Sales");
    }

    [Fact]
    public async Task Unfollowed_team_is_removed()
    {
        var client = factory.CreateClientAs("remove@example.com");
        var subscription = await Follow(client, "Sales");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Url}/{subscription.Id}")).StatusCode);
        Assert.Empty(await List(client));
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{Url}/{subscription.Id}")).StatusCode);
    }

    [Fact]
    public async Task Users_cannot_see_or_remove_the_subscriptions_of_others()
    {
        var owner = factory.CreateClientAs("private@example.com");
        var subscription = await Follow(owner, "Sales");
        var other = factory.CreateClientAs("curious@example.com", "Admin");

        Assert.Empty(await List(other));
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"{Url}/{subscription.Id}")).StatusCode);
        Assert.Single(await List(owner));
    }

    [Fact]
    public async Task Invalid_team_returns_bad_request()
    {
        var client = factory.CreateClientAs("invalid@example.com");

        foreach (var team in new[] { null, "", "   ", new string('a', 101) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Url, new { team })).StatusCode);
        }
    }

    [Fact]
    public async Task Missing_token_returns_unauthorized() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Url)).StatusCode);
}
