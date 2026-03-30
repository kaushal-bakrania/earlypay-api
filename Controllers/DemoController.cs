using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using EarlyPayAPI.Data;
using EarlyPayAPI.Models;
using EarlyPayAPI.Workers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EarlyPayAPI.Controllers;

/// <summary>
/// Demo-only endpoints for seeding realistic transaction history and simulating
/// payday scenarios. These make it easy to demo the full early-access flow without
/// having to POST individual transactions manually.
///
/// In a real system these wouldn't exist — all state changes happen via the domain
/// endpoints. But for a portfolio project they're invaluable for live demos.
/// </summary>
[ApiController]
[Route("api/demo")]
[Authorize]
public class DemoController(
    AppDbContext db,
    SettlementWorker settlementWorker) : ControllerBase
{
    private Guid CurrentUserId =>
        Guid.Parse(User.FindFirstValue(JwtRegisteredClaimNames.Sub)!);

    /// <summary>
    /// Seeds 6 months of realistic transaction history:
    /// - Monthly salary credits from "ACME CORP PAYROLL" on roughly the 25th of each month
    /// - A handful of random debit transactions (rent, groceries, etc.)
    ///
    /// Run this first, then call POST /api/salary/analyse to see the algorithm in action.
    /// </summary>
    [HttpPost("seed")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Seed()
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == CurrentUserId)
            ?? throw new KeyNotFoundException("Account not found.");

        // Clear existing transactions to make demos repeatable
        var existing = db.Transactions.Where(t => t.AccountId == account.Id);
        db.Transactions.RemoveRange(existing);

        var transactions = new List<Transaction>();
        var today        = DateTime.UtcNow;

        // Seed 6 monthly salary payments — amounts vary slightly (£2450–£2550) to test
        // the amount consistency score. Days vary ±1 around the 25th to test day score.
        var salaryAmounts = new[] { 2450m, 2500m, 2500m, 2475m, 2500m, 2525m };
        var dayOffsets    = new[] { 0, -1, 1, 0, -1, 0 };

        for (int i = 5; i >= 0; i--)
        {
            var payDate = new DateTime(today.Year, today.Month, 1, 9, 0, 0, DateTimeKind.Utc)
                .AddMonths(-i)
                .AddDays(24 + dayOffsets[5 - i]); // day 25 ± 1

            transactions.Add(new Transaction
            {
                AccountId       = account.Id,
                Amount          = salaryAmounts[5 - i],
                Type            = TransactionType.Credit,
                Status          = TransactionStatus.Settled,
                SenderReference = "ACME CORP PAYROLL",
                Description     = "Monthly salary",
                CreatedAt       = payDate
            });
        }

        // A second, less regular payment to show the algorithm correctly ignores low-confidence senders
        transactions.Add(new Transaction
        {
            AccountId       = account.Id,
            Amount          = 150m,
            Type            = TransactionType.Credit,
            Status          = TransactionStatus.Settled,
            SenderReference = "FREELANCE CLIENT",
            Description     = "Freelance invoice #001",
            CreatedAt       = today.AddMonths(-4)
        });

        // Some debits (don't affect salary detection, but make the account look realistic)
        var debits = new[]
        {
            (850m, "LANDLORD REF 7734",     "Monthly rent",       -5),
            (120m, "TESCO SUPERSTORE",       "Groceries",          -3),
            (45m,  "NETFLIX.COM",            "Subscription",       -7),
            (200m, "BRITISH GAS",            "Utility bill",      -10),
            (60m,  "AMAZON MARKETPLACE",     "Online shopping",    -2),
        };

        foreach (var (amount, reference, description, daysAgo) in debits)
        {
            transactions.Add(new Transaction
            {
                AccountId       = account.Id,
                Amount          = amount,
                Type            = TransactionType.Debit,
                Status          = TransactionStatus.Settled,
                SenderReference = reference,
                Description     = description,
                CreatedAt       = today.AddDays(daysAgo)
            });
        }

        // Set account balance to reflect a realistic post-salary state
        account.Balance          = 1800m;
        account.AvailableBalance = 1800m;

        db.Transactions.AddRange(transactions);
        await db.SaveChangesAsync();

        return Ok(new
        {
            message           = "Demo data seeded. Call POST /api/salary/analyse to run the detection algorithm.",
            transactionsAdded = transactions.Count,
            salaryPayments    = 6,
            senderReference   = "ACME CORP PAYROLL"
        });
    }

    /// <summary>
    /// Simulates payday arriving: posts a real settled salary credit from ACME CORP PAYROLL.
    /// If there's an active early access grant, the SettlementWorker will pick this up
    /// on its next run and settle the grant. Call POST /api/demo/run-settlement after this
    /// to see the reconciliation happen immediately.
    /// </summary>
    [HttpPost("simulate-payday")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> SimulatePayday([FromQuery] decimal amount = 2500m)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == CurrentUserId)
            ?? throw new KeyNotFoundException("Account not found.");

        var transaction = new Transaction
        {
            AccountId       = account.Id,
            Amount          = amount,
            Type            = TransactionType.Credit,
            Status          = TransactionStatus.Settled,
            SenderReference = "ACME CORP PAYROLL",
            Description     = "Monthly salary — simulated payday",
            CreatedAt       = DateTime.UtcNow
        };

        // This is the REAL salary landing — it will cause Balance to catch up
        // when the SettlementWorker runs (not here — the worker does the reconciliation)
        account.Balance          += amount;
        account.AvailableBalance += amount;

        db.Transactions.Add(transaction);
        await db.SaveChangesAsync();

        return Ok(new
        {
            message         = "Salary payment posted. Call POST /api/demo/run-settlement to reconcile any active early access grants.",
            amount,
            senderReference = "ACME CORP PAYROLL",
            newBalance      = account.Balance
        });
    }

    /// <summary>
    /// Simulates a missed payment scenario: forces all active grants past their settlement
    /// deadline so the next settlement run will reverse them. Useful for demoing the
    /// failure path without waiting 2 days.
    /// </summary>
    [HttpPost("simulate-missed-payment")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> SimulateMissedPayment()
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == CurrentUserId)
            ?? throw new KeyNotFoundException("Account not found.");

        var activeGrants = await db.EarlyAccessGrants
            .Where(g => g.AccountId == account.Id && g.Status == GrantStatus.Active)
            .ToListAsync();

        if (activeGrants.Count == 0)
            return Ok(new { message = "No active grants to expire." });

        // Push deadlines into the past so the settlement worker will reverse them
        foreach (var grant in activeGrants)
            grant.SettlementDeadline = DateTime.UtcNow.AddMinutes(-1);

        await db.SaveChangesAsync();

        return Ok(new
        {
            message      = $"Expired {activeGrants.Count} grant(s). Call POST /api/demo/run-settlement to trigger reversals.",
            grantsExpired = activeGrants.Count
        });
    }

    /// <summary>
    /// Manually triggers the SettlementWorker synchronously — useful in demos so you
    /// don't have to wait for the hourly Hangfire schedule.
    /// </summary>
    [HttpPost("run-settlement")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> RunSettlement()
    {
        await settlementWorker.RunAsync();
        return Ok(new { message = "Settlement worker ran successfully. Check GET /api/early-access for updated grant statuses." });
    }
}
