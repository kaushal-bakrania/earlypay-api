using EarlyPayAPI.Data;
using EarlyPayAPI.Models;
using EarlyPayAPI.Services;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace EarlyPayAPI.Workers;

/// <summary>
/// Hourly Hangfire job that reconciles active early access grants.
///
/// FOR EACH ACTIVE GRANT:
///
/// 1. SETTLEMENT (happy path):
///    A real salary payment from the same SenderReference has arrived since the grant was issued.
///    → Mark grant as Settled.
///    → Mark the real incoming transaction as Settled (it may have been Pending).
///    → Move the amount from AvailableBalance into Balance (they re-converge).
///    → Mark the provisional pending transaction as Settled.
///    → Fire webhook: early_access.settled
///
/// 2. REVERSAL (failure path):
///    The settlement deadline has passed and no matching salary arrived.
///    → Mark grant as Reversed.
///    → Deduct the provisional credit from AvailableBalance.
///    → Mark the provisional transaction as Reversed.
///    → Fire webhook: early_access.reversed
///
/// This is the core risk mechanism. In Monzo's real system this is more sophisticated
/// (partial matches, grace period extensions, fraud signals), but the fundamental
/// deadline-based reconciliation is the same idea.
/// </summary>
public class SettlementWorker(AppDbContext db, IWebhookDeliveryService webhooks, ILogger<SettlementWorker> logger)
{
    [AutomaticRetry(Attempts = 3)]
    public async Task RunAsync()
    {
        logger.LogInformation("SettlementWorker starting reconciliation run at {Time}", DateTime.UtcNow);

        var activeGrants = await db.EarlyAccessGrants
            .Where(g => g.Status == GrantStatus.Active)
            .Include(g => g.SalaryPrediction)
            .Include(g => g.Account)
            .ToListAsync();

        foreach (var grant in activeGrants)
        {
            await ProcessGrantAsync(grant);
        }

        logger.LogInformation("SettlementWorker completed. Processed {Count} active grants.", activeGrants.Count);
    }

    private async Task ProcessGrantAsync(EarlyAccessGrant grant)
    {
        // Look for a real (non-provisional) credit from the same sender that arrived
        // after the grant was issued — this is the real salary landing
        var matchingPayment = await db.Transactions
            .Where(t => t.AccountId       == grant.AccountId
                     && t.Type            == TransactionType.Credit
                     && t.Status          == TransactionStatus.Settled
                     && t.SenderReference == grant.SalaryPrediction.SenderReference
                     && t.CreatedAt       >= grant.GrantedAt
                     && t.Description     != null
                     && !t.Description.StartsWith("Early access credit"))
            .FirstOrDefaultAsync();

        if (matchingPayment is not null)
        {
            await SettleGrantAsync(grant, matchingPayment);
        }
        else if (DateTime.UtcNow > grant.SettlementDeadline)
        {
            await ReverseGrantAsync(grant);
        }
        // else: still within window, nothing to do yet
    }

    private async Task SettleGrantAsync(EarlyAccessGrant grant, Transaction realPayment)
    {
        logger.LogInformation(
            "Settling grant {GrantId}: real salary from '{Sender}' matched.",
            grant.Id, grant.SalaryPrediction.SenderReference);

        grant.Status = GrantStatus.Settled;

        // Confirm prediction
        grant.SalaryPrediction.Status = PredictionStatus.Confirmed;

        // Re-converge balances: provisional credit becomes permanent
        // Balance catches up to AvailableBalance for this amount
        grant.Account.Balance += grant.GrantedAmount;

        // Mark the provisional credit transaction as settled
        var provisionalTx = await db.Transactions
            .Where(t => t.AccountId       == grant.AccountId
                     && t.Status          == TransactionStatus.Pending
                     && t.SenderReference == grant.SalaryPrediction.SenderReference
                     && t.CreatedAt       >= grant.GrantedAt)
            .FirstOrDefaultAsync();

        if (provisionalTx is not null)
            provisionalTx.Status = TransactionStatus.Settled;

        await db.SaveChangesAsync();

        _ = webhooks.DeliverAsync(grant.Account.UserId, "early_access.settled", new
        {
            grantId         = grant.Id,
            amount          = grant.GrantedAmount,
            senderReference = grant.SalaryPrediction.SenderReference,
            settledAt       = DateTime.UtcNow
        });
    }

    private async Task ReverseGrantAsync(EarlyAccessGrant grant)
    {
        logger.LogWarning(
            "Reversing grant {GrantId}: no salary from '{Sender}' by deadline {Deadline}.",
            grant.Id, grant.SalaryPrediction.SenderReference, grant.SettlementDeadline);

        grant.Status = GrantStatus.Reversed;
        grant.SalaryPrediction.Status = PredictionStatus.Missed;

        // Claw back the provisional credit from AvailableBalance
        grant.Account.AvailableBalance -= grant.GrantedAmount;

        // Mark the provisional transaction as reversed so the audit trail is complete
        var provisionalTx = await db.Transactions
            .Where(t => t.AccountId       == grant.AccountId
                     && t.Status          == TransactionStatus.Pending
                     && t.SenderReference == grant.SalaryPrediction.SenderReference
                     && t.CreatedAt       >= grant.GrantedAt)
            .FirstOrDefaultAsync();

        if (provisionalTx is not null)
            provisionalTx.Status = TransactionStatus.Reversed;

        await db.SaveChangesAsync();

        _ = webhooks.DeliverAsync(grant.Account.UserId, "early_access.reversed", new
        {
            grantId         = grant.Id,
            amount          = grant.GrantedAmount,
            senderReference = grant.SalaryPrediction.SenderReference,
            deadline        = grant.SettlementDeadline,
            reversedAt      = DateTime.UtcNow
        });
    }
}
