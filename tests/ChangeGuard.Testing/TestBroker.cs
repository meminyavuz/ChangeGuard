using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;

namespace ChangeGuard.Testing;

/// <summary>
/// A real RabbitMQ that can be stopped and started again during a test. It has the same queues, users
/// and permissions as outside the tests.
/// </summary>
public sealed class TestBroker : IAsyncDisposable
{
    private const string Admin = "admin";

    private readonly RabbitMqContainer _container;
    private bool _prepared;

    // The port is fixed so that it stays the same when the broker is restarted.
    public int Port { get; } = FindFreePort();

    public TestBroker() =>
        _container = new RabbitMqBuilder("rabbitmq:4")
            .WithUsername(Admin)
            .WithPassword(Admin)
            .WithPortBinding(Port, 5672)
            .Build();

    public async Task StartAsync()
    {
        await _container.StartAsync();
        if (!_prepared)
        {
            await ImportDefinitionsAsync();
            _prepared = true;
        }
    }

    public Task StopAsync() => _container.StopAsync();

    /// <summary>Connects as the admin or as a service. In tests the password equals the name.</summary>
    public Task<IConnection> ConnectAsync(string user = Admin) =>
        new ConnectionFactory { HostName = "127.0.0.1", Port = Port, UserName = user, Password = user }
            .CreateConnectionAsync();

    /// <summary>Publishes an event as another service would. A string body is sent as it is.</summary>
    public async Task PublishAsync(string type, object body, Guid? id = null, DateTimeOffset? occurredAt = null)
    {
        await using var connection = await ConnectAsync();
        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true));
        var properties = new BasicProperties
        {
            MessageId = (id ?? Guid.NewGuid()).ToString(),
            Timestamp = new AmqpTimestamp((occurredAt ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds()),
            Persistent = true
        };
        var bytes = Encoding.UTF8.GetBytes(body as string ?? JsonSerializer.Serialize(body));
        await channel.BasicPublishAsync("changeguard.events", type, mandatory: true, properties, bytes);
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    // The same file that prepares the real broker; there the setup script adds the users.
    private async Task ImportDefinitionsAsync()
    {
        await using var stream = typeof(TestBroker).Assembly.GetManifestResourceStream("definitions.json")!;
        var definitions = (await JsonNode.ParseAsync(stream))!;
        definitions["users"] = new JsonArray([.. definitions["permissions"]!.AsArray()
            .Select(p => p!["user"]!.GetValue<string>())
            .Select(name => new JsonObject { ["name"] = name, ["password"] = name, ["tags"] = "" })]);

        const string path = "/tmp/definitions.json";
        await _container.CopyAsync(Encoding.UTF8.GetBytes(definitions.ToJsonString()), path);
        var result = await _container.ExecAsync(["rabbitmqctl", "import_definitions", path]);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"Preparing RabbitMQ failed: {result.Stdout} {result.Stderr}");
        }
    }

    private static int FindFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
