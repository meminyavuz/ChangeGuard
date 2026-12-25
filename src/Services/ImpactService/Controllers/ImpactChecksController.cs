using System.ComponentModel.DataAnnotations;
using ChangeGuard.Authentication;
using ChangeGuard.ImpactService.Application;
using ChangeGuard.ImpactService.Infrastructure.Services;
using ChangeGuard.ServiceClients;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ChangeGuard.ImpactService.Controllers;

/// <summary>The same names as in the Change Request Service.</summary>
public enum ColumnChangeKind
{
    Delete,
    Rename,
    ChangeType
}

public record CheckedColumn(
    [Required, StringLength(63)] string Name,
    [Required] ColumnChangeKind? Kind);

/// <param name="Schema">Null when it is not known. Then every table with this name counts.</param>
/// <param name="Columns">Null or empty when the table as a whole changes.</param>
public record CheckedTable(
    [StringLength(63)] string? Schema,
    [Required, StringLength(63)] string Name,
    [MaxLength(1600)] CheckedColumn[]? Columns);

/// <param name="Database">The name under which the tables were imported into the catalog.</param>
public record ImpactCheckRequest(
    [Required, StringLength(63)] string Database,
    [Required, MinLength(1), MaxLength(500)] CheckedTable[] Tables);

/// <summary>Tells a program, such as a build pipeline, what a change would affect. Nothing is stored.</summary>
[ApiController]
[Authorize(Policy = ClientPermissions.ReadImpact)]
[Route("api/impact-checks")]
public class ImpactChecksController(ImpactAnalyzer analyzer, ILogger<ImpactChecksController> logger) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<ImpactCheck>> Check(ImpactCheckRequest request, CancellationToken cancellationToken)
    {
        if (request.Tables.Any(t => t is null || t.Columns?.Any(c => c is null) == true))
        {
            return BadRequest();
        }

        var changes = request.Tables
            .Select(t => new TableChange(
                new TableName(t.Schema, t.Name),
                [.. (t.Columns ?? []).Select(c => new ColumnChange(c.Name, c.Kind!.Value.ToString()))]))
            .ToArray();
        var clientToken = await HttpContext.GetTokenAsync(ClientPermissions.Scheme, "access_token");
        try
        {
            return await analyzer.AnalyzeTablesAsync(request.Database, changes, clientToken!, cancellationToken);
        }
        catch (ServiceUnavailableException ex)
        {
            logger.LogWarning(ex, "Could not check the impact of {Count} tables.", changes.Length);
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                detail: "The analysis could not be completed because another service did not answer. Try again later.");
        }
    }
}
