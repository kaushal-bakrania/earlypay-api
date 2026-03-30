using EarlyPayAPI.Data;
using EarlyPayAPI.Models;
using EarlyPayAPI.Services;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace EarlyPayAPI.Workers;

/// <summary>
/// Runs hourly and reconciles every active early access grant.
///
/// Settlement: a real salary payment from the same sender arrived after the grant was issued
///   → grant marked Settled, Balance catches up to AvailableBalance, provisional tx settled.
///
/// Reversal: the settlement deadline passed with no matching salary
///   → grant marked Reversed, provisional credit clawed back from AvailableBalance.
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
            await SettleGrantAsync(grant, matchingPayment);
        else if (DateTime.UtcNow > grant.SettlementDeadline)
            await ReverseGrantAsync(grant);
        // else: still within the window, nothing to do yet
    }

    private async Task SettleGrantAsync(EarlyAccessGrant grant, Transaction realPayment)
    {
        logger.LogInformation(
            "Settling grant {GrantId}: real salary from '{Sender}' matched.",
            grant.Id, grant.SalaryPrediction.SenderReference);

        grant.Status = GrantStatus.Settled;
        grant.SalaryPrediction.Status = PredictionStatus.Confirmed;
        grant.Account.Balance += grant.GrantedAmount;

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
        grant.Account.AvailableBalance -= grant.GrantedAmount;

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
