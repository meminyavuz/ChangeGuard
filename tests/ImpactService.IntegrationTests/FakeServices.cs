using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.ImpactService.IntegrationTests;

/// <summary>Stands in for the Catalog and Change Request services.</summary>
public class FakeServices : HttpMessageHandler
{
    private record Asset(Guid Id, string Name, string Type, string OwnerTeam);
    private record SearchRequest(Guid[] AssetIds);

    private readonly ConcurrentDictionary<Guid, Asset> _assets = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentBag<Guid>> _dependents = new();
    private readonly ConcurrentDictionary<Guid, Asset[]> _changeRequests = new();
    private readonly ConcurrentDictionary<Guid, Func<CancellationToken, Task<HttpResponseMessage>>> _broken = new();

    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    public Guid AddAsset(string name, string ownerTeam = "Sales", params Guid[] uses)
    {
        var asset = new Asset(Guid.NewGuid(), name, "Service", ownerTeam);
        _assets[asset.Id] = asset;
        foreach (var target in uses)
        {
            AddDependency(asset.Id, target);
        }

        return asset.Id;
    }

    public void AddDependency(Guid asset, Guid target) => _dependents.GetOrAdd(target, _ => []).Add(asset);

    public Guid AddChangeRequest(params Guid[] assetIds)
    {
        var id = Guid.NewGuid();
        _changeRequests[id] = assetIds.Select(a => _assets[a]).ToArray();
        return id;
    }

    public void DeleteAsset(Guid id) => _assets.TryRemove(id, out _);

    /// <summary>Answers with <paramref name="response"/> when the change request or the asset is asked for.</summary>
    public void Break(Guid id, Func<CancellationToken, Task<HttpResponseMessage>> response) => _broken[id] = response;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request);
        var uri = request.RequestUri!;

        if (uri.Host == "change-requests.test" && request.Method == HttpMethod.Get)
        {
            var id = Guid.Parse(uri.Segments[^1]);
            if (_broken.TryGetValue(id, out var broken))
            {
                return await broken(cancellationToken);
            }

            return _changeRequests.TryGetValue(id, out var assets)
                ? Json(new { id, title = "Title", status = "Submitted", assets })
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (uri.Host == "catalog.test" && uri.AbsolutePath == "/api/assets/dependents/search")
        {
            var ids = (await request.Content!.ReadFromJsonAsync<SearchRequest>(cancellationToken))!.AssetIds;
            if (ids.Length is 0 or > 500)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            }

            foreach (var id in ids)
            {
                if (_broken.TryGetValue(id, out var broken))
                {
                    return await broken(cancellationToken);
                }
            }

            return Json(new
            {
                dependents = ids
                    .SelectMany(id => _dependents.TryGetValue(id, out var found) ? found.ToArray() : [])
                    .Distinct()
                    .Where(_assets.ContainsKey)
                    .Select(id => _assets[id])
                    .ToArray(),
                usages = ids
                    .SelectMany(id => _dependents.TryGetValue(id, out var found)
                        ? found.Select(user => new { assetId = user, dependsOnId = id }) : [])
                    .ToArray(),
                missingAssetIds = ids.Where(id => !_assets.ContainsKey(id)).ToArray()
            });
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    // The HTTP client factory may dispose handlers; this one is shared by the whole test class.
    protected override void Dispose(bool disposing)
    {
    }

    private static HttpResponseMessage Json(object body) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
}
