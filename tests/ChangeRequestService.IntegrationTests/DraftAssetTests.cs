using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.ChangeRequestService.IntegrationTests;

public class DraftAssetTests(ChangeRequestApiFactory factory) : IClassFixture<ChangeRequestApiFactory>
{
    private const string Path = "/api/change-requests";

    private record AssetResponse(Guid Id, string Name, string Type);
    private record DraftResponse(Guid Id, AssetResponse[] Assets);

    private static async Task<Guid> CreateDraft(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(Path, new { title = "Drop Fax column", reason = "Nobody uses it" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DraftResponse>())!.Id;
    }

    private static string Url(Guid draftId, Guid assetId) => $"{Path}/{draftId}/assets/{assetId}";

    private static async Task<HttpStatusCode> Add(HttpClient client, Guid draftId, Guid assetId) =>
        (await client.PutAsync(Url(draftId, assetId), null)).StatusCode;

    private static async Task<HttpStatusCode> Remove(HttpClient client, Guid draftId, Guid assetId) =>
        (await client.DeleteAsync(Url(draftId, assetId))).StatusCode;

    private static async Task<AssetResponse[]> Assets(HttpClient client, Guid draftId) =>
        (await client.GetFromJsonAsync<DraftResponse>($"{Path}/{draftId}"))!.Assets;

    [Fact]
    public async Task Owner_can_add_and_remove_assets_repeatedly()
    {
        var owner = factory.CreateClientAs("assets@example.com");
        var draft = await CreateDraft(owner);
        var table = factory.Catalog.AddAsset("SalesDb.Customers");
        var service = factory.Catalog.AddAsset("Billing", "Service");
        Assert.Empty(await Assets(owner, draft));

        Assert.Equal(HttpStatusCode.NoContent, await Add(owner, draft, table));
        Assert.Equal(HttpStatusCode.NoContent, await Add(owner, draft, table));
        Assert.Equal(HttpStatusCode.NoContent, await Add(owner, draft, service));
        Assert.Equal(
            [new AssetResponse(service, "Billing", "Service"), new AssetResponse(table, "SalesDb.Customers", "Table")],
            await Assets(owner, draft));

        Assert.Equal(HttpStatusCode.NoContent, await Remove(owner, draft, service));
        Assert.Equal(HttpStatusCode.NoContent, await Remove(owner, draft, service));
        Assert.Equal([new AssetResponse(table, "SalesDb.Customers", "Table")], await Assets(owner, draft));
    }

    [Fact]
    public async Task Same_asset_added_at_the_same_time_is_stored_once()
    {
        var owner = factory.CreateClientAs("parallel@example.com");
        var draft = await CreateDraft(owner);
        var asset = factory.Catalog.AddAsset("Parallel");

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Add(owner, draft, asset)));

        Assert.All(results, status => Assert.Equal(HttpStatusCode.NoContent, status));
        Assert.Single(await Assets(owner, draft));
    }

    [Fact]
    public async Task Asset_missing_from_the_catalog_returns_not_found()
    {
        var owner = factory.CreateClientAs("missing@example.com");
        var draft = await CreateDraft(owner);

        Assert.Equal(HttpStatusCode.NotFound, await Add(owner, draft, Guid.NewGuid()));
        Assert.Empty(await Assets(owner, draft));
    }

    [Fact]
    public async Task Unavailable_catalog_returns_service_unavailable()
    {
        var owner = factory.CreateClientAs("unavailable@example.com");
        var draft = await CreateDraft(owner);
        var failing = new[]
        {
            factory.Catalog.AddBroken(_ => throw new HttpRequestException("Connection refused")),
            factory.Catalog.AddBroken(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError))),
            factory.Catalog.AddBroken(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("not json")
            })),
            factory.Catalog.AddBroken(async cancellationToken =>
            {
                await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK);
            })
        };

        var results = await Task.WhenAll(failing.Select(asset => Add(owner, draft, asset)));

        Assert.All(results, status => Assert.Equal(HttpStatusCode.ServiceUnavailable, status));
        Assert.Empty(await Assets(owner, draft));
    }

    [Fact]
    public async Task Catalog_receives_the_token_of_the_user()
    {
        var owner = factory.CreateClientAs("token@example.com");
        var draft = await CreateDraft(owner);
        var asset = factory.Catalog.AddAsset("Token");

        await Add(owner, draft, asset);

        var request = Assert.Single(factory.Catalog.Requests, r => r.RequestUri!.AbsolutePath.EndsWith(asset.ToString()));
        Assert.Equal(owner.DefaultRequestHeaders.Authorization, request.Headers.Authorization);
        Assert.Equal("catalog.test", request.RequestUri!.Host);
    }

    [Fact]
    public async Task Other_users_cannot_change_the_assets_of_a_draft()
    {
        var owner = factory.CreateClientAs("asset-owner@example.com");
        var admin = factory.CreateClientAs("asset-admin@example.com", "Admin");
        var draft = await CreateDraft(owner);
        var asset = factory.Catalog.AddAsset("Private");
        Assert.Equal(HttpStatusCode.NoContent, await Add(owner, draft, asset));

        Assert.Equal(HttpStatusCode.NotFound, await Add(admin, draft, factory.Catalog.AddAsset("Other")));
        Assert.Equal(HttpStatusCode.NotFound, await Remove(admin, draft, asset));
        Assert.Equal(HttpStatusCode.Unauthorized, await Add(factory.CreateClient(), draft, asset));
        Assert.Equal(HttpStatusCode.Unauthorized, await Remove(factory.CreateClient(), draft, asset));
        Assert.Single(await Assets(owner, draft));
    }
}
