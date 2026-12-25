using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ChangeGuard.Scripts.IntegrationTests;

public record ReceivedRequest(string Method, string Path, string? Authorization, JsonElement? Body, string Query = "");

/// <summary>Runs changeguard.sh in a Linux container, against a fake ChangeGuard on this machine.</summary>
public sealed class ScriptFixture : IAsyncLifetime
{
    public const string Secret = "secret-of-the-client";

    private WebApplication _server = null!;
    private IContainer _container = null!;
    private int _port;

    public ConcurrentQueue<ReceivedRequest> Requests { get; } = new();

    /// <summary>Answers everything except the request for a token.</summary>
    public Func<ReceivedRequest, IResult> Answer { get; set; } = _ => Results.NotFound();

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _server = builder.Build();
        _server.Run(async context =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync();
            var request = new ReceivedRequest(
                context.Request.Method,
                context.Request.Path,
                context.Request.Headers.Authorization,
                body.Length == 0 ? null : JsonSerializer.Deserialize<JsonElement>(body),
                context.Request.QueryString.Value ?? "");
            Requests.Enqueue(request);
            var result = request.Path == "/api/auth/token" ? Token(request.Body!.Value) : Answer(request);
            await result.ExecuteAsync(context);
        });
        await _server.StartAsync();
        _port = new Uri(_server.Urls.Single()).Port;

        await TestcontainersSettings.ExposeHostPortsAsync((ushort)_port);
        var image = new ImageFromDockerfileBuilder()
            .WithDockerfileDirectory(AppContext.BaseDirectory)
            .WithDockerfile("Dockerfile")
            .Build();
        await image.CreateAsync();
        _container = new ContainerBuilder(image)
            .WithResourceMapping(
                File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "changeguard.sh")), FilePath.Of("/work/changeguard.sh"))
            .WithResourceMapping(
                File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "changeguard.jq")), FilePath.Of("/work/changeguard.jq"))
            .Build();
        await _container.StartAsync();
    }

    private static IResult Token(JsonElement body) =>
        body.GetProperty("clientSecret").GetString() == Secret
            ? Results.Json(new { accessToken = "token-of-" + body.GetProperty("clientId").GetString() })
            : Results.Problem(statusCode: 401);

    public Task WriteFileAsync(string path, string content) =>
        _container.CopyAsync(Encoding.UTF8.GetBytes(content), path);

    public Task<ExecResult> RunAsync(params string[] arguments) =>
        RunWithAsync(["CHANGEGUARD_ALLOW_HTTP=true"], arguments);

    /// <summary>Later settings replace the default ones.</summary>
    public Task<ExecResult> RunWithAsync(string[] settings, params string[] arguments) =>
        _container.ExecAsync(
        [
            "env",
            $"CHANGEGUARD_URL=http://host.testcontainers.internal:{_port}",
            $"GITHUB_API_URL=http://host.testcontainers.internal:{_port}",
            "CHANGEGUARD_CLIENT_ID=client-1", $"CHANGEGUARD_CLIENT_SECRET={Secret}",
            .. settings, "bash", "/work/changeguard.sh", .. arguments
        ]);

    /// <summary>Only reads the SQL, without the script and without a server.</summary>
    public async Task<string[]> ReadChangesAsync(string sql)
    {
        await WriteFileAsync("/work/read.sql", sql);
        var result = await _container.ExecAsync(
        [
            "jq", "-L", "/work", "-Rsc",
            "include \"changeguard\"; [read_sql(\"read.sql\")] | combine | question(\"shop\")", "/work/read.sql"
        ]);
        return result.ExitCode == 0
            ? Describe(JsonSerializer.Deserialize<JsonElement>(result.Stdout))
            : throw new InvalidOperationException(result.Stderr);
    }

    /// <summary>For example "public.Customers: Delete Fax". A table alone changes as a whole.</summary>
    public static string[] Describe(JsonElement question) =>
        [.. question.GetProperty("tables").EnumerateArray().SelectMany(t =>
        {
            var name = t.GetProperty("name").GetString();
            var table = t.GetProperty("schema").GetString() is { } schema ? $"{schema}.{name}" : name!;
            var columns = t.GetProperty("columns").EnumerateArray()
                .Select(c => $"{table}: {c.GetProperty("kind")} {c.GetProperty("name")}").ToArray();
            return columns.Length == 0 ? [table] : columns;
        })];

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
        await _server.DisposeAsync();
    }
}
