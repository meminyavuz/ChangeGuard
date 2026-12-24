using System.Net;
using System.Net.Http.Json;
using ChangeGuard.ApprovalService.Infrastructure.Persistence;
using ChangeGuard.Testing;

namespace ChangeGuard.ApprovalService.IntegrationTests;

public class DecisionEventTests(ApprovalApiFactory factory) : IClassFixture<ApprovalApiFactory>
{
    [Fact]
    public async Task Every_decision_is_published_with_the_person_who_made_it()
    {
        var id = factory.Others.AddChangeRequest("owner@example.com", risk: "High");
        var url = $"/api/change-requests/{id}/approval";
        Assert.Equal(HttpStatusCode.Created, (await factory.CreateClientAs("owner@example.com").PostAsync(url, null)).StatusCode);
        var first = factory.CreateClientAs("first@example.com", "Approver");
        Assert.Equal(HttpStatusCode.OK, (await first.PostAsync($"{url}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await first.PostAsync($"{url}/approve", null)).StatusCode);
        var second = factory.CreateClientAs("second@example.com", "Approver");
        Assert.Equal(HttpStatusCode.OK, (await second.PostAsJsonAsync($"{url}/reject", new { reason = "Too risky" })).StatusCode);

        var events = await factory.Services.OutboxEventsAsync<ApprovalDbContext>(id);
        Assert.Equal(
            [
                ("approval.started", "owner@example.com"),
                ("approval.decided", "first@example.com"),
                ("approval.decided", "second@example.com"),
                ("approval.completed", "second@example.com")
            ],
            events.Select(e => (e.Type, e.ActorName!)));
        Assert.Equal(("Approved", null), (events[1].Text("outcome"), events[1].Text("comment")));
        Assert.Equal(("Rejected", "Too risky"), (events[2].Text("outcome"), events[2].Text("comment")));
    }
}
