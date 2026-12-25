using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.ImpactService.IntegrationTests;

/// <summary>Stands in for the Catalog and Change Request services.</summary>
public class FakeServices : HttpMessageHandler
{
    private record Asset(Guid Id, string Name, string Type, string OwnerTeam);
    private record ColumnFilter(Guid AssetId, string[] Names);
    private record SearchRequest(Guid[] AssetIds, ColumnFilter[] Columns);
    private record TableName(string? Schema, string Name);
    private record TableSearchRequest(string Database, TableName[] Tables);

    private static readonly DateTimeOffset March = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly ConcurrentDictionary<Guid, Asset> _assets = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentBag<Guid>> _dependents = new();
    private readonly ConcurrentDictionary<(Guid Asset, Guid Target), string[]> _knownColumns = new();
    private readonly ConcurrentDictionary<Guid, string[]> _tableColumns = new();
    private readonly ConcurrentDictionary<Guid, object[]> _changeRequests = new();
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

    public Guid AddChangeRequest(params Guid[] assetIds) =>
        AddColumnRequest([.. assetIds.Select(a => (a, Array.Empty<string>()))]);

    public Guid AddColumnRequest(params (Guid Asset, string[] Columns)[] assets) => AddColumnRequest("Delete", assets);

    public Guid AddColumnRequest(string kind, params (Guid Asset, string[] Columns)[] assets)
    {
        var id = Guid.NewGuid();
        _changeRequests[id] = [.. assets.Select(a =>
        {
            var asset = _assets[a.Asset];
            return new
            {
                asset.Id, asset.Name, asset.Type,
                columnChanges = a.Columns.Select(name => new { name, dataType = "text", kind })
            };
        })];
        return id;
    }

    public Guid AddTable(string name, params string[] columns)
    {
        var id = AddAsset(name);
        _tableColumns[id] = columns;
        return id;
    }

    /// <summary>Adds a user of a table that uses only these columns.</summary>
    public Guid AddColumnUser(string name, Guid table, params string[] columns) =>
        AddColumnUserOf("Sales", name, table, columns);

    public Guid AddColumnUserOf(string ownerTeam, string name, Guid table, params string[] columns)
    {
        var id = AddAsset(name, ownerTeam, table);
        _knownColumns[(id, table)] = columns;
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

        if (uri.Host == "catalog.test" && uri.AbsolutePath == "/api/assets/tables/search")
        {
            var search = (await request.Content!.ReadFromJsonAsync<TableSearchRequest>(cancellationToken))!;
            return Json(search.Tables.Select(t => new
            {
                t.Schema, t.Name, assets = _assets.Values.Where(a => a.Name == $"{search.Database}.{t.Name}")
            }));
        }

        if (uri.Host == "catalog.test" && uri.AbsolutePath == "/api/assets/dependents/search")
        {
            var search = (await request.Content!.ReadFromJsonAsync<SearchRequest>(cancellationToken))!;
            var ids = search.AssetIds;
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

            var filters = search.Columns.ToDictionary(c => c.AssetId, c => c.Names);
            var usages = (
                from target in ids
                where _dependents.ContainsKey(target)
                from user in _dependents[target]
                let names = filters.GetValueOrDefault(target)
                let known = _knownColumns.GetValueOrDefault((user, target))
                let used = names is null ? null : (known ?? []).Intersect(names).ToArray()
                let unknown = names is not null && known is null
                where used is null || used.Length > 0 || unknown
                select new
                {
                    assetId = user,
                    dependsOnId = target,
                    columns = used?.Select(column => new { name = column, lastSeenAt = March }),
                    unknownColumns = unknown
                }).ToArray();

            return Json(new
            {
                dependents = usages
                    .Select(u => u.assetId)
                    .Distinct()
                    .Where(_assets.ContainsKey)
                    .Select(id => _assets[id])
                    .ToArray(),
                usages,
                missingAssetIds = ids.Where(id => !_assets.ContainsKey(id)).ToArray(),
                missingColumns = filters.SelectMany(f => f.Value
                    .Except(_tableColumns.GetValueOrDefault(f.Key) ?? [])
                    .Select(name => new { assetId = f.Key, name }))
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
