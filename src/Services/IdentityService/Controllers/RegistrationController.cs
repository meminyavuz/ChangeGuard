using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using ChangeGuard.IdentityService.Infrastructure.Email;
using ChangeGuard.IdentityService.Infrastructure.Identity;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MimeKit;
using Npgsql;

namespace ChangeGuard.IdentityService.Controllers;

public record RegisterRequest([Required, EmailAddress, StringLength(256)] string Email);

public record ConfirmRequest([Required, StringLength(100)] string Code, [Required] string Password);

/// <summary>
/// The password is chosen together with the code from the email. If it were chosen before, someone could
/// register the address of another person and wait for that person to confirm it.
/// </summary>
[ApiController]
[Route("api/auth")]
public class RegistrationController(
    UserManager<ApplicationUser> userManager,
    IdentityDbContext db,
    IEmailSender emails,
    ILogger<RegistrationController> logger) : ControllerBase
{
    private const int MaxEmailsPerHour = 5;
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromHours(24);

    /// <summary>The answer is the same whether or not the address has an account.</summary>
    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        if (!MailboxAddress.TryParse(request.Email, out var mailbox) || mailbox.Address != request.Email)
        {
            ModelState.AddModelError(nameof(request.Email), "The email address is not valid.");
            return ValidationProblem(ModelState);
        }

        var now = DateTimeOffset.UtcNow;
        var normalizedEmail = userManager.NormalizeEmail(request.Email)!;
        await db.RegistrationRequests.Where(r => r.CreatedAt < now - CodeLifetime).ExecuteDeleteAsync(cancellationToken);

        var recent = await db.RegistrationRequests.CountAsync(
            r => r.NormalizedEmail == normalizedEmail && r.CreatedAt > now.AddHours(-1), cancellationToken);
        if (recent < MaxEmailsPerHour)
        {
            var hasAccount = await db.Users.AnyAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken);
            var code = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

            // Saved only when the email was sent, so a failed attempt does not count.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            db.RegistrationRequests.Add(new RegistrationRequest(
                request.Email, normalizedEmail, hasAccount ? null : Hash(code)));
            await db.SaveChangesAsync(cancellationToken);
            try
            {
                await (hasAccount
                    ? SendAccountExistsAsync(request.Email, cancellationToken)
                    : SendCodeAsync(request.Email, code, cancellationToken));
            }
            catch (EmailNotSentException ex)
            {
                logger.LogError(ex, "A registration email could not be sent.");
                return Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    detail: "The email could not be sent. Try again later.");
            }

            await transaction.CommitAsync(cancellationToken);
        }

        return Accepted(new { Message = "Check your email to continue." });
    }

    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm(ConfirmRequest request)
    {
        var codeHash = Hash(request.Code);
        var oldest = DateTimeOffset.UtcNow - CodeLifetime;
        var registration = await db.RegistrationRequests.AsNoTracking()
            .SingleOrDefaultAsync(r => r.CodeHash == codeHash && r.CreatedAt > oldest);
        if (registration is null)
        {
            return InvalidCode();
        }

        var user = new ApplicationUser
        {
            UserName = registration.Email,
            Email = registration.Email,
            EmailConfirmed = true
        };
        await using var transaction = await db.Database.BeginTransactionAsync();

        IdentityResult result;
        try
        {
            result = await userManager.CreateAsync(user, request.Password);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            // Another code for the same address was confirmed at the same time.
            return InvalidCode();
        }

        if (result.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
        {
            return InvalidCode();
        }

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(error.Code, error.Description);
            }

            return ValidationProblem(ModelState);
        }

        var roleResult = await userManager.AddToRoleAsync(user, RoleNames.User);
        if (!roleResult.Succeeded)
        {
            throw new InvalidOperationException($"Could not grant the default role: {roleResult}");
        }

        await db.RegistrationRequests
            .Where(r => r.NormalizedEmail == registration.NormalizedEmail)
            .ExecuteDeleteAsync();
        await transaction.CommitAsync();
        return StatusCode(StatusCodes.Status201Created, new { user.Id, user.Email });
    }

    private static byte[] Hash(string code) => SHA256.HashData(Encoding.UTF8.GetBytes(code));

    private ObjectResult InvalidCode() => Problem(
        statusCode: StatusCodes.Status400BadRequest,
        detail: "The code is wrong, expired or already used.");

    private Task SendCodeAsync(string email, string code, CancellationToken cancellationToken) => emails.SendAsync(
        email,
        "Finish your ChangeGuard registration",
        $"""
        Use this code to choose a password and create your ChangeGuard account:

        {code}

        It is valid for 24 hours. If you did not ask for an account, ignore this email.
        """,
        cancellationToken);

    private Task SendAccountExistsAsync(string email, CancellationToken cancellationToken) => emails.SendAsync(
        email,
        "You already have a ChangeGuard account",
        """
        Someone tried to register this address, but it already has a ChangeGuard account.
        If it was you, sign in with your password. Otherwise, ignore this email.
        """,
        cancellationToken);
}
