using System.Security.Claims;
using EarlyPayAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EarlyPayAPI.Controllers;

[ApiController]
[Route("api/accounts")]
[Authorize] // all account endpoints require a valid JWT
public class AccountsController(IAccountService accountService) : ControllerBase
{
    // Helper: extract the user's ID from the JWT sub claim
    private Guid CurrentUserId =>
        Guid.Parse(User.FindFirstValue(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub)!);

    /// <summary>Get the current user's account balance and early access status.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(DTOs.Accounts.AccountResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAccount()
    {
        try
        {
            var account = await accountService.GetAccountAsync(CurrentUserId);
            return Ok(account);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }

    /// <summary>Enable or disable early salary access for this account.</summary>
    [HttpPatch("early-access")]
    [ProducesResponseType(typeof(DTOs.Accounts.AccountResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ToggleEarlyAccess([FromQuery] bool enabled)
    {
        try
        {
            var account = await accountService.ToggleEarlyAccessAsync(CurrentUserId, enabled);
            return Ok(account);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }
}
