using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

/// <summary>Stands in for the Catalog Service; unknown assets return 404.</summary>
public class FakeCatalog : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>> _responses = new();

    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    public Guid AddAsset(string name, string type = "Table")
    {
        var id = Guid.NewGuid();
        Respond(id, _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { id, name, type, ownerTeam = "Sales" })
        }));
        return id;
    }

    public Guid AddTable(string name, params string[] columns)
    {
        var id = AddAsset(name);
        _responses[$"/api/assets/{id}/columns"] = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                columns = columns.Select(c => new { name = c, dataType = "text", usedBy = Array.Empty<object>() }),
                unknownUsers = Array.Empty<object>()
            })
        });
        return id;
    }

    public void BreakColumns(Guid id) => _responses[$"/api/assets/{id}/columns"] = _ => throw new HttpRequestException("Connection refused");

    public Guid AddBroken(Func<CancellationToken, Task<HttpResponseMessage>> response)
    {
        var id = Guid.NewGuid();
        Respond(id, response);
        return id;
    }

    private void Respond(Guid id, Func<CancellationToken, Task<HttpResponseMessage>> response) =>
        _responses[$"/api/assets/{id}"] = response;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request);
        return _responses.TryGetValue(request.RequestUri!.AbsolutePath, out var response)
            ? response(cancellationToken)
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    // The HTTP client factory may dispose handlers; this one is shared by the whole test class.
    protected override void Dispose(bool disposing)
    {
    }
}
