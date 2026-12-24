using System.ComponentModel.DataAnnotations;
using ChangeGuard.IdentityService.Infrastructure.Identity;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using ChangeGuard.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.IdentityService.Controllers;

public record CreateApiClientRequest(
    [Required, StringLength(ApiClient.NameMaxLength)]
    [RegularExpression("[a-z0-9][a-z0-9-]*", ErrorMessage = "Use lowercase letters, digits and hyphens.")]
    string Name,
    [Required, MinLength(1)] string[] Permissions);

public record ApiClientResponse(Guid Id, string Name, IReadOnlyList<string> Permissions, DateTimeOffset CreatedAt);

/// <summary>The secret is only part of this answer; it cannot be read later.</summary>
public record CreatedApiClientResponse(Guid Id, string Name, string Secret);

[ApiController]
[Authorize(Roles = RoleNames.Admin)]
[Route("api/clients")]
public class ApiClientsController(IdentityDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<ApiClientResponse>> List() =>
        await db.ApiClients
            .OrderBy(c => c.Name)
            .Select(c => new ApiClientResponse(c.Id, c.Name, c.Permissions, c.CreatedAt))
            .ToListAsync();

    [HttpPost]
    public async Task<IActionResult> Create(CreateApiClientRequest request)
    {
        if (request.Permissions.Except(ClientPermissionNames.All).Any())
        {
            ModelState.AddModelError(
                nameof(request.Permissions), $"Known permissions: {string.Join(", ", ClientPermissionNames.All)}.");
            return ValidationProblem(ModelState);
        }

        var client = new ApiClient(request.Name, request.Permissions);
        var secret = client.RenewSecret();
        db.ApiClients.Add(client);
        AddEvent("client.created", client);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict, detail: "A client with this name already exists.");
        }

        return StatusCode(StatusCodes.Status201Created, new CreatedApiClientResponse(client.Id, client.Name, secret));
    }

    [HttpPost("{id:guid}/secret")]
    public async Task<IActionResult> RenewSecret(Guid id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (await LockAsync(id) is not { } client)
        {
            return NotFound();
        }

        var secret = client.RenewSecret();
        AddEvent("client.secret-renewed", client);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Ok(new { Secret = secret });
    }

    /// <summary>Tokens that the client already has stay valid until they expire.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (await LockAsync(id) is not { } client)
        {
            return NotFound();
        }

        db.ApiClients.Remove(client);
        AddEvent("client.deleted", client);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return NoContent();
    }

    // Simultaneous changes to the same client wait for each other.
    private async Task<ApiClient?> LockAsync(Guid id) =>
        (await db.ApiClients
            .FromSql($"""SELECT * FROM "ApiClients" WHERE "Id" = {id} FOR UPDATE""")
            .ToListAsync())
            .SingleOrDefault();

    private void AddEvent(string type, ApiClient client) =>
        db.AddEvent(type, User.ToEventActor(), new ApiClientEvent(client.Id, client.Name, client.Permissions));
}
