using ChangeGuard.ImpactService.Application;
using ChangeGuard.ImpactService.Infrastructure.Services;
using ChangeGuard.ServiceClients;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace ChangeGuard.ImpactService.Controllers;

[ApiController]
[Route("api/change-requests/{id:guid}/impact")]
public class ImpactController(ImpactAnalyzer analyzer, ILogger<ImpactController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<Impact>> Get(Guid id, CancellationToken cancellationToken)
    {
        var accessToken = await HttpContext.GetTokenAsync("access_token");
        try
        {
            var impact = await analyzer.AnalyzeAsync(id, accessToken!, cancellationToken);
            return impact is null ? NotFound() : impact;
        }
        catch (ServiceUnavailableException ex)
        {
            logger.LogWarning(ex, "Could not analyze change request {ChangeRequestId}.", id);
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                detail: "The analysis could not be completed because another service did not answer. Try again later.");
        }
    }
}
