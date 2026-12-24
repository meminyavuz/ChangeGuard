using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace ChangeGuard.IdentityService.Infrastructure.Email;

public record SmtpSettings(string Host, int Port, string From, string? UserName, string? Password, bool RequireTls);

public class SmtpEmailSender(SmtpSettings settings) : IEmailSender
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public async Task SendAsync(string to, string subject, string text, CancellationToken cancellationToken)
    {
        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(settings.From));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = text };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            using var client = new SmtpClient();
            // With StartTls, the connection fails when the server offers no encryption.
            await client.ConnectAsync(
                settings.Host, settings.Port,
                settings.RequireTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None, timeout.Token);
            if (settings.UserName is not null)
            {
                await client.AuthenticateAsync(settings.UserName, settings.Password ?? "", timeout.Token);
            }

            await client.SendAsync(message, timeout.Token);
            await client.DisconnectAsync(quit: true, timeout.Token);
        }
        catch (Exception ex) when (
            ex is SocketException or IOException or ProtocolException or CommandException
                or AuthenticationException or SslHandshakeException or NotSupportedException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new EmailNotSentException($"No usable answer from the mail server {settings.Host}.", ex);
        }
    }
}
