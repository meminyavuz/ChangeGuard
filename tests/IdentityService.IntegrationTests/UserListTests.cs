using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace ChangeGuard.IdentityService.IntegrationTests;

public class UserListTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string Url = "/api/users";
    private const string Password = "Test123!";

    private record UserItem(Guid Id, string Email, string[] Roles);
    private record PageResponse(UserItem[] Items, int Page, int PageSize, int TotalCount);

    private HttpClient ClientWith(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Admin_finds_users_by_a_part_of_the_email_and_by_role()
    {
        var (adminId, token) = await factory.CreateAdminAsync("zeynep.list@example.com");
        var ayse = await factory.CreateAccountAsync("Ayse_list@example.com", Password);
        await factory.CreateAccountAsync("ayseXlist@example.com", Password);
        var admin = ClientWith(token);
        Task<PageResponse?> List(string query) => admin.GetFromJsonAsync<PageResponse>(Url + query);

        // "_" is not a wildcard.
        var found = Assert.Single((await List("?search=aYSE_"))!.Items);
        Assert.Equal((ayse, "Ayse_list@example.com"), (found.Id, found.Email));
        Assert.Equal(["User"], found.Roles);

        var byRole = Assert.Single((await List("?search=list@&role=Admin"))!.Items);
        Assert.Equal(adminId, byRole.Id);
        Assert.Equal(["Admin", "User"], byRole.Roles);
        Assert.Equal(0, (await List("?search=list@&role=Approver"))!.TotalCount);

        var second = (await List("?search=list@&page=2&pageSize=2"))!;
        Assert.Equal((3, 2), (second.TotalCount, second.Page));
        Assert.Equal(adminId, Assert.Single(second.Items).Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{Url}?pageSize=101")).StatusCode);
    }

    [Fact]
    public async Task Only_admins_see_the_users()
    {
        await factory.CreateAccountAsync("curious@example.com", Password);
        var login = await factory.CreateClient().PostAsJsonAsync(
            "/api/auth/login", new { email = "curious@example.com", password = Password });
        var token = (await login.Content.ReadFromJsonAsync<Dictionary<string, object>>())!["accessToken"].ToString()!;

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ClientWith(token).GetAsync(Url)).StatusCode);
    }
}
