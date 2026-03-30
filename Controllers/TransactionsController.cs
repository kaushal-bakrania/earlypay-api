using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using EarlyPayAPI.DTOs.Transactions;
using EarlyPayAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EarlyPayAPI.Controllers;

[ApiController]
[Route("api/transactions")]
[Authorize]
public class TransactionsController(ITransactionService transactionService) : ControllerBase
{
    private Guid CurrentUserId =>
        Guid.Parse(User.FindFirstValue(JwtRegisteredClaimNames.Sub)!);

    /// <summary>
    /// List transactions for the current user's account, newest first, paginated.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(List<TransactionResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTransactions(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        pageSize = Math.Min(pageSize, 100); // cap to prevent oversized responses
        try
        {
            var transactions = await transactionService.GetTransactionsAsync(CurrentUserId, page, pageSize);
            return Ok(transactions);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Post a new transaction (credit or debit). Credits increase both Balance and AvailableBalance.
    /// Debits require sufficient AvailableBalance (which accounts for any active early-access grants).
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(TransactionResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CreateTransaction([FromBody] CreateTransactionRequest request)
    {
        try
        {
            var transaction = await transactionService.CreateTransactionAsync(CurrentUserId, request);
            return StatusCode(StatusCodes.Status201Created, transaction);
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
}
