using System.Net.Http.Json;
using System.Text.Json;
using ChangeGuard.IdentityService.Infrastructure.Email;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace ChangeGuard.IdentityService.IntegrationTests;

public class SmtpEmailSenderTests : IAsyncLifetime
{
    private readonly IContainer _mailpit = new ContainerBuilder("axllent/mailpit:v1.27")
        .WithPortBinding(1025, assignRandomHostPort: true)
        .WithPortBinding(8025, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8025).ForPath("/readyz")))
        .Build();

    public Task InitializeAsync() => _mailpit.StartAsync();

    public Task DisposeAsync() => _mailpit.DisposeAsync().AsTask();

    private SmtpEmailSender Sender(bool requireTls, int? port = null) => new(new SmtpSettings(
        _mailpit.Hostname, port ?? _mailpit.GetMappedPublicPort(1025), "ChangeGuard <no-reply@changeguard.test>",
        null, null, requireTls));

    [Fact]
    public async Task Email_reaches_the_mail_server()
    {
        await Sender(requireTls: false).SendAsync("o'brien@example.com", "Hello", "Şifre: abc", CancellationToken.None);

        using var http = new HttpClient();
        var api = $"http://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(8025)}/api/v1/message/latest";
        var email = await http.GetFromJsonAsync<JsonElement>(api);
        Assert.Equal("Hello", email.GetProperty("Subject").GetString());
        Assert.Equal("o'brien@example.com", email.GetProperty("To")[0].GetProperty("Address").GetString());
        Assert.Equal("Şifre: abc", email.GetProperty("Text").GetString()!.Trim());
    }

    [Fact]
    public async Task Missing_encryption_or_server_is_reported()
    {
        // This server offers no encryption.
        await Assert.ThrowsAsync<EmailNotSentException>(() =>
            Sender(requireTls: true).SendAsync("a@example.com", "Hello", "Text", CancellationToken.None));
        await Assert.ThrowsAsync<EmailNotSentException>(() =>
            Sender(requireTls: false, port: 1).SendAsync("a@example.com", "Hello", "Text", CancellationToken.None));
    }
}
