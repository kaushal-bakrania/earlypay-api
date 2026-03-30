using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using EarlyPayAPI.DTOs.Salary;
using EarlyPayAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EarlyPayAPI.Controllers;

[ApiController]
[Route("api/salary")]
[Authorize]
public class SalaryController(ISalaryDetectionService salaryService) : ControllerBase
{
    private Guid CurrentUserId =>
        Guid.Parse(User.FindFirstValue(JwtRegisteredClaimNames.Sub)!);

    /// <summary>
    /// Run the salary detection algorithm against the last 6 months of transactions.
    /// Returns all generated predictions with their confidence scores.
    /// Scores above 0.85 and within 3 days of the predicted date are early-access eligible.
    /// </summary>
    [HttpPost("analyse")]
    [ProducesResponseType(typeof(List<SalaryPredictionResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Analyse()
    {
        try
        {
            var predictions = await salaryService.AnalyseAndPredictAsync(CurrentUserId);
            return Ok(predictions);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }

    /// <summary>Get all saved salary predictions without re-running the analysis.</summary>
    [HttpGet("predictions")]
    [ProducesResponseType(typeof(List<SalaryPredictionResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPredictions()
    {
        try
        {
            var predictions = await salaryService.GetPredictionsAsync(CurrentUserId);
            return Ok(predictions);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }
}
