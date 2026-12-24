namespace ChangeGuard.IdentityService.Infrastructure.Email;

public interface IEmailSender
{
    /// <exception cref="EmailNotSentException">The mail server did not accept the message.</exception>
    Task SendAsync(string to, string subject, string text, CancellationToken cancellationToken);
}

public class EmailNotSentException(string message, Exception innerException) : Exception(message, innerException);
