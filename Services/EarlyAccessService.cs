using EarlyPayAPI.Data;
using EarlyPayAPI.DTOs.EarlyAccess;
using EarlyPayAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace EarlyPayAPI.Services;

public class EarlyAccessService(AppDbContext db, IWebhookDeliveryService webhooks) : IEarlyAccessService
{
    public async Task<EarlyAccessGrantResponse> RequestGrantAsync(Guid userId, Guid salaryPredictionId)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == userId)
            ?? throw new KeyNotFoundException("Account not found.");

        if (!account.EarlyAccessEnabled)
            throw new InvalidOperationException("Early access is disabled for this account.");

        var prediction = await db.SalaryPredictions
            .FirstOrDefaultAsync(sp => sp.Id == salaryPredictionId && sp.AccountId == account.Id)
            ?? throw new KeyNotFoundException("Salary prediction not found.");

        // Guard 1: confidence threshold
        if (prediction.ConfidenceScore < SalaryDetectionService.EarlyAccessThreshold)
            throw new InvalidOperationException(
                $"Confidence score {prediction.ConfidenceScore:F4} is below the required threshold of {SalaryDetectionService.EarlyAccessThreshold}.");

        // Guard 2: timing window — must be within 3 days of predicted pay date
        var daysUntil = (prediction.PredictedDate - DateTime.UtcNow).TotalDays;
        if (daysUntil < 0 || daysUntil > 3)
            throw new InvalidOperationException(
                $"Early access can only be requested within 3 days of the predicted pay date ({prediction.PredictedDate:yyyy-MM-dd}). Days until pay: {daysUntil:F1}.");

        // Guard 3: idempotency — only one active grant per prediction
        var existingGrant = await db.EarlyAccessGrants
            .FirstOrDefaultAsync(g => g.SalaryPredictionId == salaryPredictionId
                                   && g.Status == GrantStatus.Active);

        if (existingGrant is not null)
            throw new InvalidOperationException("An active early access grant already exists for this prediction.");

        // Issue the provisional credit:
        // - AvailableBalance increases immediately (user can spend it now)
        // - Balance does NOT change yet (it will update when real salary arrives)
        // This is the core double-entry split: balance divergence is intentional.
        var grant = new EarlyAccessGrant
        {
            AccountId          = account.Id,
            SalaryPredictionId = salaryPredictionId,
            GrantedAmount      = prediction.PredictedAmount,
            GrantedAt          = DateTime.UtcNow,
            // Settlement deadline: predicted date + 2 days grace period
            SettlementDeadline = prediction.PredictedDate.AddDays(2),
            Status             = GrantStatus.Active
        };

        // Record the provisional credit as a Pending transaction so there's a full audit trail
        var provisionalCredit = new Transaction
        {
            AccountId       = account.Id,
            Amount          = prediction.PredictedAmount,
            Type            = TransactionType.Credit,
            Status          = TransactionStatus.Pending, // not yet settled
            SenderReference = prediction.SenderReference,
            Description     = $"Early access credit — predicted salary from {prediction.SenderReference}"
        };

        account.AvailableBalance += prediction.PredictedAmount;

        db.EarlyAccessGrants.Add(grant);
        db.Transactions.Add(provisionalCredit);
        await db.SaveChangesAsync();

        // Fire the webhook asynchronously — failure here must not roll back the grant
        _ = webhooks.DeliverAsync(userId, "early_access.granted", new
        {
            grantId          = grant.Id,
            amount           = grant.GrantedAmount,
            senderReference  = prediction.SenderReference,
            settlementDeadline = grant.SettlementDeadline
        });

        return ToResponse(grant, prediction.SenderReference);
    }

    public async Task<List<EarlyAccessGrantResponse>> GetGrantsAsync(Guid userId)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == userId)
            ?? throw new KeyNotFoundException("Account not found.");

        return await db.EarlyAccessGrants
            .Where(g => g.AccountId == account.Id)
            .Include(g => g.SalaryPrediction)
            .OrderByDescending(g => g.GrantedAt)
            .Select(g => ToResponse(g, g.SalaryPrediction.SenderReference))
            .ToListAsync();
    }

    private static EarlyAccessGrantResponse ToResponse(EarlyAccessGrant g, string senderRef) => new()
    {
        Id                 = g.Id,
        AccountId          = g.AccountId,
        SalaryPredictionId = g.SalaryPredictionId,
        GrantedAmount      = g.GrantedAmount,
        GrantedAt          = g.GrantedAt,
        SettlementDeadline = g.SettlementDeadline,
        Status             = g.Status,
        SenderReference    = senderRef
    };
}
