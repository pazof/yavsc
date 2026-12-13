using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Yavsc.Abstract.Updates;
using Yavsc.Api.Services;

namespace Yavsc.ApiControllers;

[ApiController]
[AllowAnonymous]
[Route(Constants.APIPrefix + "/postit/updates")]
public sealed class PostItUpdateController(IAppUpdateService updates) : ControllerBase
{
    [HttpGet("android")]
    [EndpointSummary("Obtenir la mise a jour Android PostIt disponible")]
    [ProducesResponseType<AppUpdateResponse>(200)]
    [ProducesResponseType<ProblemDetails>(400)]
    [ResponseCache(Duration = 300, Location = ResponseCacheLocation.Any)]
    public async Task<ActionResult<AppUpdateResponse>> Android(
        [FromQuery] string current,
        [FromQuery] string architecture,
        [FromQuery] bool insider = false,
        CancellationToken ct = default)
    {
        if (!ApplicationSemanticVersion.TryParse(current, out _))
            return ValidationProblem("La version 'current' doit respecter SemVer.");
        if (architecture is not ("arm64" or "x64"))
            return ValidationProblem("L'architecture doit etre 'arm64' ou 'x64'.");

        return Ok(await updates.GetAndroidUpdateAsync(current, architecture, insider, ct));
    }
}
