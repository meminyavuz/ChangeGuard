using ChangeGuard.ImpactService.Application;
using ChangeGuard.ServiceClients;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace ChangeGuard.ImpactService.Controllers;

[ApiController]
[Route("api")]
public class ImpactController(ImpactAnalyzer analyzer, ILogger<ImpactController> logger) : ControllerBase
{
    [HttpGet("change-requests/{id:guid}/impact")]
    public Task<ActionResult<Impact>> GetForRequest(Guid id, CancellationToken cancellationToken) =>
        Analyze(id, analyzer.AnalyzeRequestAsync, cancellationToken);

    /// <summary>Lets a user look at the consequences before writing a change request.</summary>
    [HttpGet("assets/{id:guid}/impact")]
    public Task<ActionResult<Impact>> GetForAsset(Guid id, CancellationToken cancellationToken) =>
        Analyze(id, analyzer.AnalyzeAssetAsync, cancellationToken);

    private async Task<ActionResult<Impact>> Analyze(
        Guid id, Func<Guid, string, CancellationToken, Task<Impact?>> analyze, CancellationToken cancellationToken)
    {
        var accessToken = await HttpContext.GetTokenAsync("access_token");
        try
        {
            var impact = await analyze(id, accessToken!, cancellationToken);
            return impact is null ? NotFound() : impact;
        }
        catch (ServiceUnavailableException ex)
        {
            logger.LogWarning(ex, "Could not analyze {Id}.", id);
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                detail: "The analysis could not be completed because another service did not answer. Try again later.");
        }
    }
}
