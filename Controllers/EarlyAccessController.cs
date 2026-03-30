using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using EarlyPayAPI.DTOs.EarlyAccess;
using EarlyPayAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EarlyPayAPI.Controllers;

[ApiController]
[Route("api/early-access")]
[Authorize]
public class EarlyAccessController(IEarlyAccessService earlyAccessService) : ControllerBase
{
    private Guid CurrentUserId =>
        Guid.Parse(User.FindFirstValue(JwtRegisteredClaimNames.Sub)!);

    /// <summary>
    /// Request early salary access for a given prediction.
    /// Requires confidence > 0.85 and being within 3 days of the predicted pay date.
    /// Issues a provisional credit to AvailableBalance immediately.
    /// </summary>
    [HttpPost("{predictionId:guid}")]
    [ProducesResponseType(typeof(EarlyAccessGrantResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> RequestGrant(Guid predictionId)
    {
        try
        {
            var grant = await earlyAccessService.RequestGrantAsync(CurrentUserId, predictionId);
            return StatusCode(StatusCodes.Status201Created, grant);
        }
        catch (InvalidOperationException ex)
        {
            return UnprocessableEntity(new { error = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }

    /// <summary>List all early access grants for the current account.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(List<EarlyAccessGrantResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetGrants()
    {
        try
        {
            var grants = await earlyAccessService.GetGrantsAsync(CurrentUserId);
            return Ok(grants);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }
}
