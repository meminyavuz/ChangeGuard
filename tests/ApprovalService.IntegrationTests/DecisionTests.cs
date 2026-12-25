using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.ApprovalService.IntegrationTests;

public class DecisionTests(ApprovalApiFactory factory) : IClassFixture<ApprovalApiFactory>
{
    private const string Owner = "owner@example.com";
    private const string First = "first@example.com";
    private const string Second = "second@example.com";
    private readonly FakeServices _others = factory.Others;

    private record Decision(string ApproverEmail, string Outcome, string? Comment, DateTimeOffset DecidedAt);
    private record ApprovalResponse(
        string Status, int RequiredApprovals, int ApprovalCount, DateTimeOffset? CompletedAt, Decision[] Decisions);
    private record PageResponse(ApprovalSummary[] Items);
    private record ApprovalSummary(Guid ChangeRequestId);

    private static string Url(Guid id) => $"/api/change-requests/{id}/approval";

    private async Task<Guid> StartApproval(string risk = "High")
    {
        var id = _others.AddChangeRequest(Owner, risk: risk);
        var response = await factory.CreateClientAs(Owner).PostAsync(Url(id), null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return id;
    }

    private async Task<HttpStatusCode> Approve(Guid id, string email, string role = "Approver") =>
        (await factory.CreateClientAs(email, role).PostAsync($"{Url(id)}/approve", null)).StatusCode;

    private async Task<HttpStatusCode> Reject(Guid id, string email, string? reason = "Too risky", string role = "Approver") =>
        (await factory.CreateClientAs(email, role).PostAsJsonAsync($"{Url(id)}/reject", new { reason })).StatusCode;

    private async Task<ApprovalResponse> Get(Guid id) =>
        (await factory.CreateClientAs("reader@example.com").GetFromJsonAsync<ApprovalResponse>(Url(id)))!;

    [Theory]
    [InlineData("Low")]
    [InlineData("Medium")]
    public async Task One_approval_is_enough_for_lower_risks(string risk)
    {
        var id = await StartApproval(risk);

        var response = await factory.CreateClientAs(First, "Approver")
            .PostAsJsonAsync($"{Url(id)}/approve", new { comment = "  Looks fine  " });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var approval = await Get(id);
        Assert.Equal(("Approved", 1), (approval.Status, approval.ApprovalCount));
        Assert.NotNull(approval.CompletedAt);
        var decision = Assert.Single(approval.Decisions);
        Assert.Equal((First, "Approved", "Looks fine"), (decision.ApproverEmail, decision.Outcome, decision.Comment));
    }

    [Theory]
    [InlineData("High")]
    [InlineData("Unknown")]
    public async Task Two_different_people_must_approve_higher_risks(string risk)
    {
        var id = await StartApproval(risk);

        Assert.Equal(HttpStatusCode.OK, await Approve(id, First));
        var pending = await Get(id);
        Assert.Equal(("Pending", 1), (pending.Status, pending.ApprovalCount));
        Assert.Null(pending.CompletedAt);
        Assert.Equal(HttpStatusCode.Conflict, await Approve(id, First));
        Assert.Equal(HttpStatusCode.Conflict, await Reject(id, First));

        Assert.Equal(HttpStatusCode.OK, await Approve(id, Second));
        var approved = await Get(id);
        Assert.Equal("Approved", approved.Status);
        Assert.Equal([First, Second], approved.Decisions.Select(d => d.ApproverEmail));
    }

    [Fact]
    public async Task One_rejection_rejects_the_request()
    {
        var id = await StartApproval();
        Assert.Equal(HttpStatusCode.OK, await Approve(id, First));

        Assert.Equal(HttpStatusCode.OK, await Reject(id, Second, "The report still needs it"));

        var approval = await Get(id);
        Assert.Equal(("Rejected", 1), (approval.Status, approval.ApprovalCount));
        Assert.NotNull(approval.CompletedAt);
        Assert.Equal(("Rejected", "The report still needs it"), (approval.Decisions[^1].Outcome, approval.Decisions[^1].Comment));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Final_result_does_not_change(bool approved)
    {
        var id = await StartApproval("Low");
        Assert.Equal(HttpStatusCode.OK, approved ? await Approve(id, First) : await Reject(id, First));

        Assert.Equal(HttpStatusCode.Conflict, await Approve(id, Second));
        Assert.Equal(HttpStatusCode.Conflict, await Reject(id, Second));
        Assert.Equal(approved ? "Approved" : "Rejected", (await Get(id)).Status);
    }

    [Fact]
    public async Task Only_approvers_other_than_the_requester_can_decide()
    {
        var id = await StartApproval();

        foreach (var (email, role) in new[] { (Owner, "Approver"), (First, "User"), (First, "Admin") })
        {
            Assert.Equal(HttpStatusCode.Forbidden, await Approve(id, email, role));
            Assert.Equal(HttpStatusCode.Forbidden, await Reject(id, email, role: role));
        }

        var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync($"{Url(id)}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync($"{Url(id)}/reject", null)).StatusCode);
        Assert.Empty((await Get(id)).Decisions);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Rejection_needs_a_reason(string? reason)
    {
        var id = await StartApproval();

        Assert.Equal(HttpStatusCode.BadRequest, await Reject(id, First, reason));
        Assert.Equal(HttpStatusCode.BadRequest, await Reject(id, First, new string('a', 1001)));
        Assert.Equal("Pending", (await Get(id)).Status);
    }

    [Fact]
    public async Task Cancelled_request_cannot_be_decided()
    {
        var id = await StartApproval();
        _others.SetChangeRequest(id, Owner, "Cancelled");

        Assert.Equal(HttpStatusCode.Conflict, await Approve(id, First));
        Assert.Equal(HttpStatusCode.Conflict, await Reject(id, First));
        Assert.Empty((await Get(id)).Decisions);
    }

    [Fact]
    public async Task Decision_is_not_saved_when_the_request_cannot_be_checked()
    {
        var id = await StartApproval();
        _others.SetChangeRequest(id, _ => throw new HttpRequestException("Connection refused"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, await Approve(id, First));
        Assert.Empty((await Get(id)).Decisions);
    }

    [Fact]
    public async Task Unknown_approval_returns_not_found()
    {
        Assert.Equal(HttpStatusCode.NotFound, await Approve(Guid.NewGuid(), First));
        Assert.Equal(HttpStatusCode.NotFound, await Reject(Guid.NewGuid(), First));
    }

    [Fact]
    public async Task Simultaneous_decisions_are_both_counted_after_a_retry()
    {
        var id = await StartApproval();
        var arrived = 0;
        var bothArrived = new TaskCompletionSource();
        _others.SetChangeRequest(id, async cancellationToken =>
        {
            if (Interlocked.Increment(ref arrived) == 2)
            {
                bothArrived.SetResult();
            }

            await bothArrived.Task.WaitAsync(cancellationToken);
            return FakeServices.ChangeRequest(id, Owner, "Submitted");
        });

        var results = await Task.WhenAll(Approve(id, First), Approve(id, Second));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], results.Order());
        Assert.Equal(("Pending", 1), ((await Get(id)).Status, (await Get(id)).ApprovalCount));
        Assert.Equal(HttpStatusCode.OK, await Approve(id, results[0] == HttpStatusCode.OK ? Second : First));
        Assert.Equal("Approved", (await Get(id)).Status);
    }

    [Fact]
    public async Task List_can_be_filtered_by_result()
    {
        var approved = await StartApproval("Low");
        var rejected = await StartApproval("Low");
        await Approve(approved, First);
        await Reject(rejected, First);
        var client = factory.CreateClientAs("filter@example.com");

        async Task<Guid[]> Ids(string status) =>
            (await client.GetFromJsonAsync<PageResponse>($"/api/approvals?pageSize=100&status={status}"))!
            .Items.Select(a => a.ChangeRequestId).ToArray();

        var approvedIds = await Ids("Approved");
        Assert.Contains(approved, approvedIds);
        Assert.DoesNotContain(rejected, approvedIds);
        Assert.Contains(rejected, await Ids("Rejected"));
    }

    [Fact]
    public async Task Approver_finds_what_waits_for_their_decision()
    {
        var waiting = await StartApproval();
        var decided = await StartApproval();
        var finished = await StartApproval("Low");
        var own = _others.AddChangeRequest(First);
        (await factory.CreateClientAs(First).PostAsync(Url(own), null)).EnsureSuccessStatusCode();
        await Approve(decided, First);
        await Approve(finished, Second);

        async Task<Guid[]> Waiting(string email) =>
            (await factory.CreateClientAs(email, "Approver")
                .GetFromJsonAsync<PageResponse>("/api/approvals?pageSize=100&awaitingMe=true"))!
            .Items.Select(a => a.ChangeRequestId).Intersect([waiting, decided, finished, own]).ToArray();

        Assert.Equal([waiting], await Waiting(First));
        Assert.Equal([own, decided, waiting], await Waiting(Second));
    }

    [Fact]
    public async Task Approvals_of_certain_requests_can_be_read_together()
    {
        var first = await StartApproval();
        await StartApproval();
        var client = factory.CreateClientAs("reader@example.com");

        var page = (await client.GetFromJsonAsync<PageResponse>(
            $"/api/approvals?changeRequestId={first}&changeRequestId={Guid.NewGuid()}"))!;

        Assert.Equal([first], page.Items.Select(a => a.ChangeRequestId));
        var tooMany = string.Join('&', Enumerable.Range(0, 101).Select(_ => $"changeRequestId={Guid.NewGuid()}"));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/approvals?{tooMany}")).StatusCode);
    }
}
