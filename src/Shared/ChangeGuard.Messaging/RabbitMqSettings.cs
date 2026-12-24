using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;

namespace ChangeGuard.Messaging;

internal static class RabbitMqSettings
{
    /// <summary>Every event of every service goes to this topic exchange.</summary>
    public const string Exchange = "changeguard.events";

    public static ConnectionFactory CreateConnectionFactory(IConfiguration configuration, string clientName)
    {
        string Required(string name) => configuration[$"RabbitMq:{name}"]
            ?? throw new InvalidOperationException($"Setting 'RabbitMq:{name}' is missing.");

        return new ConnectionFactory
        {
            HostName = Required("Host"),
            Port = configuration.GetValue("RabbitMq:Port", 5672),
            UserName = Required("UserName"),
            Password = Required("Password"),
            ClientProvidedName = clientName,
            // The background services reconnect themselves.
            AutomaticRecoveryEnabled = false
        };
    }
}
