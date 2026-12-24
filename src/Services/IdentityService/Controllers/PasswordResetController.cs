using System.ComponentModel.DataAnnotations;
using ChangeGuard.IdentityService.Infrastructure.Email;
using ChangeGuard.IdentityService.Infrastructure.Identity;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using ChangeGuard.IdentityService.Infrastructure.Security;
using ChangeGuard.Messaging;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.IdentityService.Controllers;

public record ForgotPasswordRequest([Required, EmailAddress, Mailbox, StringLength(256)] string Email);

public record ResetPasswordRequest([Required, StringLength(100)] string Code, [Required] string Password);

[ApiController]
[Route("api/auth")]
public class PasswordResetController(
    UserManager<ApplicationUser> userManager,
    IdentityDbContext db,
    IEmailSender emails,
    ILogger<PasswordResetController> logger) : ControllerBase
{
    private const int MaxEmailsPerHour = 5;

    // Shorter than for a registration, because this code opens an existing account.
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromHours(1);

    /// <summary>The answer is the same whether or not the address has an account.</summary>
    [HttpPost("forgot-password")]
    public async Task<IActionResult> Forgot(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        var oldest = DateTimeOffset.UtcNow - CodeLifetime;
        var normalizedEmail = userManager.NormalizeEmail(request.Email)!;
        await db.PasswordResetRequests.Where(r => r.CreatedAt < oldest).ExecuteDeleteAsync(cancellationToken);

        // Older requests were just deleted, so these are the ones of the last hour.
        var recent = await db.PasswordResetRequests.CountAsync(
            r => r.NormalizedEmail == normalizedEmail, cancellationToken);
        if (recent < MaxEmailsPerHour)
        {
            // The code goes to the address of the account, never to the one in the request: different
            // characters can be normalized to the same letter, and that address may belong to someone else.
            var accountEmail = await db.Users
                .Where(u => u.NormalizedEmail == normalizedEmail)
                .Select(u => u.Email)
                .SingleOrDefaultAsync(cancellationToken);
            var code = RandomSecret.Create();

            // Saved only when the email was sent, so a failed attempt does not count.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            db.PasswordResetRequests.Add(new PasswordResetRequest(
                normalizedEmail, accountEmail is null ? null : RandomSecret.Hash(code)));
            await db.SaveChangesAsync(cancellationToken);
            try
            {
                await (accountEmail is null
                    ? SendNoAccountAsync(request.Email, cancellationToken)
                    : SendCodeAsync(accountEmail, code, cancellationToken));
            }
            catch (EmailNotSentException ex)
            {
                logger.LogError(ex, "A password reset email could not be sent.");
                return Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    detail: "The email could not be sent. Try again later.");
            }

            await transaction.CommitAsync(cancellationToken);
        }

        return Accepted(new { Message = "Check your email to continue." });
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> Reset(ResetPasswordRequest request)
    {
        var codeHash = RandomSecret.Hash(request.Code);
        var oldest = DateTimeOffset.UtcNow - CodeLifetime;
        await using var transaction = await db.Database.BeginTransactionAsync();

        var normalizedEmail = await db.PasswordResetRequests
            .Where(r => r.CodeHash == codeHash && r.CreatedAt > oldest)
            .Select(r => r.NormalizedEmail)
            .SingleOrDefaultAsync();
        // Locking the account makes simultaneous resets wait for each other, so only one code is used.
        var user = (await db.Users
            .FromSql($"""SELECT * FROM "AspNetUsers" WHERE "NormalizedEmail" = {normalizedEmail} FOR UPDATE""")
            .ToListAsync())
            .SingleOrDefault();
        if (user is null
            || await db.PasswordResetRequests.Where(r => r.NormalizedEmail == normalizedEmail).ExecuteDeleteAsync() == 0)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                detail: "The code is wrong, expired or already used.");
        }

        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        // A password can only be added to an account without one. Nothing is saved when it is rejected.
        user.PasswordHash = null;
        var result = await userManager.AddPasswordAsync(user, request.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(error.Code, error.Description);
            }

            return ValidationProblem(ModelState);
        }

        db.AddEvent(
            "password.reset", new EventActor(user.Id, user.Email!), new PasswordResetEvent(user.Id, user.Email!));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        try
        {
            await SendChangedAsync(user.Email!, CancellationToken.None);
        }
        catch (EmailNotSentException ex)
        {
            // The password is already changed, so the request did succeed.
            logger.LogError(ex, "The notice about a changed password could not be sent.");
        }

        return NoContent();
    }

    private Task SendCodeAsync(string email, string code, CancellationToken cancellationToken) => emails.SendAsync(
        email,
        "Reset your ChangeGuard password",
        $"""
        Use this code to choose a new password for your ChangeGuard account:

        {code}

        It is valid for one hour. If you did not ask for it, ignore this email; your password stays the same.
        """,
        cancellationToken);

    private Task SendNoAccountAsync(string email, CancellationToken cancellationToken) => emails.SendAsync(
        email,
        "Your ChangeGuard password",
        """
        Someone asked to reset the password of this address, but it has no ChangeGuard account.
        If it was you, try another address or register. Otherwise, ignore this email.
        """,
        cancellationToken);

    private Task SendChangedAsync(string email, CancellationToken cancellationToken) => emails.SendAsync(
        email,
        "Your ChangeGuard password was changed",
        """
        The password of your ChangeGuard account was just changed with a code from this mailbox.
        If it was not you, someone else can read your emails: secure your mailbox first, then reset the password again.
        """,
        cancellationToken);
}
