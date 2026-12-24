using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.ApprovalService.IntegrationTests;

public class StatusForClientsTests(ApprovalApiFactory factory) : IClassFixture<ApprovalApiFactory>
{
    private const string Permission = "approvals:read";
    private const string Owner = "owner@example.com";
    private readonly HttpClient _machine = factory.Identity.SignInClient(factory.CreateClient(), Permission);

    private static string Url(Guid id) => $"/api/change-requests/{id}/approval";

    private async Task<string> Status(Guid id)
    {
        var response = await _machine.GetAsync($"{Url(id)}/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private async Task<Guid> StartApproval()
    {
        var id = factory.Others.AddChangeRequest(Owner, risk: "Low");
        Assert.Equal(HttpStatusCode.Created, (await factory.CreateClientAs(Owner).PostAsync(Url(id), null)).StatusCode);
        return id;
    }

    private Task<HttpResponseMessage> Decide(Guid id, string decision) =>
        factory.CreateClientAs("approver@example.com", "Approver")
            .PostAsJsonAsync($"{Url(id)}/{decision}", new { reason = "Still used" });

    // The whole answer is compared, because it must not contain names or emails.
    [Fact]
    public async Task Status_follows_the_approval()
    {
        var id = factory.Others.AddChangeRequest(Owner, risk: "Low");
        Assert.Equal("""{"status":"NotStarted"}""", await Status(id));

        var approved = await StartApproval();
        Assert.Equal("""{"status":"Pending"}""", await Status(approved));
        Assert.Equal(HttpStatusCode.OK, (await Decide(approved, "approve")).StatusCode);
        Assert.Equal("""{"status":"Approved"}""", await Status(approved));

        var rejected = await StartApproval();
        Assert.Equal(HttpStatusCode.OK, (await Decide(rejected, "reject")).StatusCode);
        Assert.Equal("""{"status":"Rejected"}""", await Status(rejected));
    }

    [Fact]
    public async Task Request_cancelled_after_its_approval_is_not_approved()
    {
        var id = await StartApproval();
        Assert.Equal(HttpStatusCode.OK, (await Decide(id, "approve")).StatusCode);

        factory.Others.SetChangeRequest(id, Owner, "Cancelled");

        Assert.Equal("""{"status":"Cancelled"}""", await Status(id));
    }

    [Fact]
    public async Task Unknown_request_returns_not_found() =>
        Assert.Equal(HttpStatusCode.NotFound, (await _machine.GetAsync($"{Url(Guid.NewGuid())}/status")).StatusCode);

    [Fact]
    public async Task Without_the_change_request_service_there_is_no_answer()
    {
        var id = await StartApproval();
        Assert.Equal(HttpStatusCode.OK, (await Decide(id, "approve")).StatusCode);

        factory.Others.SetStatus(id, _ => throw new HttpRequestException("Connection refused"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await _machine.GetAsync($"{Url(id)}/status")).StatusCode);
    }

    [Fact]
    public async Task Status_needs_the_token_of_a_machine_with_the_permission()
    {
        var id = await StartApproval();

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync($"{Url(id)}/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClientAs(Owner).GetAsync($"{Url(id)}/status")).StatusCode);
        foreach (var permissions in new string[][] { [], ["something:else"] })
        {
            var machine = factory.Identity.SignInClient(factory.CreateClient(), permissions);
            Assert.Equal(HttpStatusCode.Forbidden, (await machine.GetAsync($"{Url(id)}/status")).StatusCode);
        }
    }

    [Fact]
    public async Task Machine_can_do_nothing_else()
    {
        var id = await StartApproval();

        Assert.Equal(HttpStatusCode.Unauthorized, (await _machine.GetAsync("/api/approvals")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _machine.GetAsync(Url(id))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _machine.PostAsync(Url(id), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _machine.PostAsync($"{Url(id)}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _machine.GetAsync("/api/does-not-exist")).StatusCode);
    }
}
