using System.ComponentModel.DataAnnotations;
using MimeKit;

namespace ChangeGuard.IdentityService.Infrastructure.Email;

/// <summary>Accepts one plain address, without a display name, a second address or extra headers.</summary>
public class MailboxAttribute() : ValidationAttribute("The email address is not valid.")
{
    public override bool IsValid(object? value) =>
        value is null || (value is string email && MailboxAddress.TryParse(email, out var mailbox) && mailbox.Address == email);
}
