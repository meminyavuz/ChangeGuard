using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using ChangeGuard.Testing;

namespace ChangeGuard.ApprovalService.IntegrationTests;

/// <summary>Stands in for the Change Request and Impact services.</summary>
public class FakeServices : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>> _responses = new();

    public static readonly Guid ChangedAsset = Guid.NewGuid();

    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    public Guid AddChangeRequest(string ownerEmail, string status = "Submitted", string risk = "High")
    {
        var id = Guid.NewGuid();
        SetChangeRequest(id, ownerEmail, status);
        SetImpact(id, _ => Task.FromResult(Impact(id, risk)));
        return id;
    }

    public void SetChangeRequest(Guid id, string ownerEmail, string status)
    {
        SetChangeRequest(id, _ => Task.FromResult(ChangeRequest(id, ownerEmail, status)));
        SetStatus(id, _ => Task.FromResult(Json(new { status })));
    }

    public void SetStatus(Guid id, Func<CancellationToken, Task<HttpResponseMessage>> response) =>
        _responses[$"change-requests.test/api/change-requests/{id}/status"] = response;

    public static HttpResponseMessage ChangeRequest(Guid id, string ownerEmail, string status) => Json(new
    {
        id,
        title = "Drop Fax column",
        ownerId = TestIdentity.UserId(ownerEmail),
        ownerEmail,
        status
    });

    public void SetChangeRequest(Guid id, Func<CancellationToken, Task<HttpResponseMessage>> response) =>
        _responses[$"change-requests.test/api/change-requests/{id}"] = response;

    public void SetImpact(Guid id, Func<CancellationToken, Task<HttpResponseMessage>> response) =>
        _responses[$"impact.test/api/change-requests/{id}/impact"] = response;

    public static HttpResponseMessage Impact(Guid id, string risk) => Json(new
    {
        changeRequestId = id,
        risk,
        score = 70,
        reasons = new[] { new { kind = "AffectedTeams", count = (int?)2, points = 30 }, new { kind = "ColumnRemoved", count = (int?)null, points = 20 } },
        affectedAssetCount = 1,
        affectedTeamCount = 1,
        affectedAssets = new[]
        {
            new { id = Guid.NewGuid(), name = "Billing", type = "Service", ownerTeam = "Finance", level = 1, uses = new[] { ChangedAsset },
                columnUsages = new[] { new { assetId = ChangedAsset, columns = new[] { new { name = "Fax", lastSeenAt = DateTimeOffset.UnixEpoch } }, unknown = true } } }
        },
        missingColumns = new[] { new { assetId = ChangedAsset, assetName = "Customers", name = "Telex" } },
        missingAssets = new[] { new { id = Guid.NewGuid(), name = "OldTable", type = "Table" } }
    });

    private static HttpResponseMessage Json(object body) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request);
        return _responses.TryGetValue(request.RequestUri!.Host + request.RequestUri.AbsolutePath, out var response)
            ? response(cancellationToken)
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    // The HTTP client factory may dispose handlers; this one is shared by the whole test class.
    protected override void Dispose(bool disposing)
    {
    }
}
