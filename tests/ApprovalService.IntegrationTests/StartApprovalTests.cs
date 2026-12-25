using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.ApprovalService.IntegrationTests;

public class StartApprovalTests(ApprovalApiFactory factory) : IClassFixture<ApprovalApiFactory>
{
    private const string Owner = "owner@example.com";
    private const string Approver = "approver@example.com";
    private readonly FakeServices _others = factory.Others;

    private record UsedColumn(string Name, DateTimeOffset? LastSeenAt);
    private record ColumnUsage(Guid AssetId, UsedColumn[] Columns, bool Unknown);
    private record MissingColumn(Guid AssetId, string AssetName, string Name);
    private record AffectedAsset(string Name, string Type, string OwnerTeam, int Level, Guid[] Uses, ColumnUsage[] ColumnUsages);
    private record MissingAsset(string Name, string Type);
    private record Reason(string Kind, int? Count, int Points);
    private record ApprovalResponse(
        Guid ChangeRequestId, string Title, string RequesterEmail, string Risk, int RequiredApprovals, string Status,
        string StartedByEmail, DateTimeOffset StartedAt, int AffectedAssetCount, int AffectedTeamCount,
        AffectedAsset[] AffectedAssets, MissingAsset[] MissingAssets, MissingColumn[] MissingColumns,
        int? Score, Reason[] Reasons);

    private static string Url(Guid id) => $"/api/change-requests/{id}/approval";

    private Task<HttpResponseMessage> Start(Guid id, string email = Owner, string role = "User") =>
        factory.CreateClientAs(email, role).PostAsync(Url(id), null);

    private async Task<HttpStatusCode> Get(Guid id) =>
        (await factory.CreateClientAs("reader@example.com").GetAsync(Url(id))).StatusCode;

    [Theory]
    [InlineData(Owner, "User")]
    [InlineData(Approver, "Approver")]
    public async Task Owner_or_approver_starts_and_everyone_can_read(string email, string role)
    {
        var id = _others.AddChangeRequest(Owner);

        var response = await Start(id, email, role);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var approval = (await factory.CreateClientAs("reader@example.com")
            .GetFromJsonAsync<ApprovalResponse>(response.Headers.Location))!;
        Assert.Equal((id, "Drop Fax column", Owner, email),
            (approval.ChangeRequestId, approval.Title, approval.RequesterEmail, approval.StartedByEmail));
        Assert.Equal(("High", "Pending", 1, 1),
            (approval.Risk, approval.Status, approval.AffectedAssetCount, approval.AffectedTeamCount));
        Assert.Equal(70, approval.Score);
        Assert.Equal([new Reason("AffectedTeams", 2, 30), new Reason("ColumnRemoved", null, 20)], approval.Reasons);
        var affected = Assert.Single(approval.AffectedAssets);
        Assert.Equal(new AffectedAsset("Billing", "Service", "Finance", 1, [], []), affected with { Uses = [], ColumnUsages = [] });
        Assert.Equal([FakeServices.ChangedAsset], affected.Uses);
        var usage = Assert.Single(affected.ColumnUsages);
        Assert.Equal((FakeServices.ChangedAsset, true), (usage.AssetId, usage.Unknown));
        Assert.Equal([new UsedColumn("Fax", DateTimeOffset.UnixEpoch)], usage.Columns);
        Assert.Equal([new MissingColumn(FakeServices.ChangedAsset, "Customers", "Telex")], approval.MissingColumns);
        Assert.Equal([new MissingAsset("OldTable", "Table")], approval.MissingAssets);
        Assert.InRange(approval.StartedAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Admin")]
    public async Task Others_cannot_start_an_approval(string role)
    {
        var id = _others.AddChangeRequest(Owner);

        Assert.Equal(HttpStatusCode.Forbidden, (await Start(id, "someone@example.com", role)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await Get(id));
    }

    [Theory]
    [InlineData("Low", 1)]
    [InlineData("Medium", 1)]
    [InlineData("High", 2)]
    [InlineData("Unknown", 2)]
    public async Task Required_approvals_depend_on_the_risk(string risk, int required)
    {
        var response = await Start(_others.AddChangeRequest(Owner, risk: risk));

        var approval = (await response.Content.ReadFromJsonAsync<ApprovalResponse>())!;
        Assert.Equal((risk, required), (approval.Risk, approval.RequiredApprovals));
    }

    [Theory]
    [InlineData("Draft")]
    [InlineData("Cancelled")]
    public async Task Request_that_is_not_submitted_returns_conflict(string status)
    {
        var id = _others.AddChangeRequest(Owner, status);

        Assert.Equal(HttpStatusCode.Conflict, (await Start(id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await Get(id));
    }

    [Fact]
    public async Task Second_start_returns_conflict_and_keeps_the_first_result()
    {
        var id = _others.AddChangeRequest(Owner, risk: "Low");
        Assert.Equal(HttpStatusCode.Created, (await Start(id)).StatusCode);
        _others.SetImpact(id, _ => Task.FromResult(FakeServices.Impact(id, "High")));

        Assert.Equal(HttpStatusCode.Conflict, (await Start(id)).StatusCode);
        var approval = await factory.CreateClientAs(Owner).GetFromJsonAsync<ApprovalResponse>(Url(id));
        Assert.Equal("Low", approval!.Risk);
    }

    [Fact]
    public async Task Only_one_of_two_simultaneous_starts_succeeds()
    {
        var id = _others.AddChangeRequest(Owner);
        var arrived = 0;
        var bothArrived = new TaskCompletionSource();
        _others.SetImpact(id, async cancellationToken =>
        {
            if (Interlocked.Increment(ref arrived) == 2)
            {
                bothArrived.SetResult();
            }

            await bothArrived.Task.WaitAsync(cancellationToken);
            return FakeServices.Impact(id, "High");
        });

        var responses = await Task.WhenAll(Start(id), Start(id, Approver, "Approver"));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
    }

    [Fact]
    public async Task Unknown_request_returns_not_found()
    {
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await Start(id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await Get(id));
    }

    [Theory]
    [InlineData("error")]
    [InlineData("invalid risk")]
    public async Task Failing_service_returns_service_unavailable_and_saves_nothing(string failure)
    {
        var impactFails = _others.AddChangeRequest(Owner);
        _others.SetImpact(impactFails, _ => Task.FromResult(failure == "error"
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : FakeServices.Impact(impactFails, "Enormous")));
        var requestFails = _others.AddChangeRequest(Owner);
        _others.SetChangeRequest(requestFails, _ => throw new HttpRequestException("Connection refused"));

        foreach (var id in new[] { impactFails, requestFails })
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Start(id)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, await Get(id));
        }
    }

    [Fact]
    public async Task Slow_impact_analysis_is_awaited()
    {
        var id = _others.AddChangeRequest(Owner);
        _others.SetImpact(id, async cancellationToken =>
        {
            // Longer than the 5 seconds other calls get; an analysis may take up to 15.
            await Task.Delay(TimeSpan.FromSeconds(6), cancellationToken);
            return FakeServices.Impact(id, "Low");
        });

        Assert.Equal(HttpStatusCode.Created, (await Start(id)).StatusCode);
    }

    [Fact]
    public async Task Token_of_the_user_is_sent_to_both_services()
    {
        var id = _others.AddChangeRequest("forwarded@example.com");
        var client = factory.CreateClientAs("forwarded@example.com");

        (await client.PostAsync(Url(id), null)).EnsureSuccessStatusCode();

        var hosts = _others.Requests
            .Where(r => Equals(r.Headers.Authorization, client.DefaultRequestHeaders.Authorization))
            .Select(r => r.RequestUri!.Host);
        Assert.Equal(["change-requests.test", "impact.test"], hosts);
    }

    [Fact]
    public async Task Missing_token_returns_unauthorized()
    {
        var anonymous = factory.CreateClient();
        var url = Url(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/approvals")).StatusCode);
    }
}

public class ApprovalListTests(ApprovalApiFactory factory) : IClassFixture<ApprovalApiFactory>
{
    private record ApprovalSummary(Guid ChangeRequestId, string Risk, int? Score, string Status);
    private record PageResponse(ApprovalSummary[] Items, int Page, int PageSize, int TotalCount);

    [Fact]
    public async Task List_is_paged_with_the_newest_first()
    {
        var client = factory.CreateClientAs("list@example.com");
        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var id = factory.Others.AddChangeRequest("list@example.com");
            (await client.PostAsync($"/api/change-requests/{id}/approval", null)).EnsureSuccessStatusCode();
            ids.Insert(0, id);
        }

        var all = (await client.GetFromJsonAsync<PageResponse>("/api/approvals?status=Pending"))!;
        var secondPage = (await client.GetFromJsonAsync<PageResponse>("/api/approvals?page=2&pageSize=2"))!;

        Assert.Equal(ids, all.Items.Select(a => a.ChangeRequestId));
        Assert.All(all.Items, a => Assert.Equal(70, a.Score));
        Assert.Equal((1, 20, 3), (all.Page, all.PageSize, all.TotalCount));
        Assert.Equal([ids[2]], secondPage.Items.Select(a => a.ChangeRequestId));
        foreach (var query in new[] { "status=Lost", "page=0", "pageSize=101" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/approvals?{query}")).StatusCode);
        }
    }
}
