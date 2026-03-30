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

        if (prediction.ConfidenceScore < SalaryDetectionService.EarlyAccessThreshold)
            throw new InvalidOperationException(
                $"Confidence score {prediction.ConfidenceScore:F4} is below the required threshold of {SalaryDetectionService.EarlyAccessThreshold}.");

        var daysUntil = (prediction.PredictedDate - DateTime.UtcNow).TotalDays;
        if (daysUntil < 0 || daysUntil > 3)
            throw new InvalidOperationException(
                $"Early access can only be requested within 3 days of the predicted pay date ({prediction.PredictedDate:yyyy-MM-dd}). Days until pay: {daysUntil:F1}.");

        var existingGrant = await db.EarlyAccessGrants
            .FirstOrDefaultAsync(g => g.SalaryPredictionId == salaryPredictionId
                                   && g.Status == GrantStatus.Active);
        if (existingGrant is not null)
            throw new InvalidOperationException("An active early access grant already exists for this prediction.");

        // AvailableBalance increases immediately so the user can spend the credit now.
        // Balance stays unchanged until the real salary arrives and the grant is settled.
        var grant = new EarlyAccessGrant
        {
            AccountId          = account.Id,
            SalaryPredictionId = salaryPredictionId,
            GrantedAmount      = prediction.PredictedAmount,
            GrantedAt          = DateTime.UtcNow,
            SettlementDeadline = prediction.PredictedDate.AddDays(2),
            Status             = GrantStatus.Active
        };

        var provisionalCredit = new Transaction
        {
            AccountId       = account.Id,
            Amount          = prediction.PredictedAmount,
            Type            = TransactionType.Credit,
            Status          = TransactionStatus.Pending,
            SenderReference = prediction.SenderReference,
            Description     = $"Early access credit — predicted salary from {prediction.SenderReference}"
        };

        account.AvailableBalance += prediction.PredictedAmount;

        db.EarlyAccessGrants.Add(grant);
        db.Transactions.Add(provisionalCredit);
        await db.SaveChangesAsync();

        // Fire-and-forget — webhook failure must never roll back the grant.
        _ = webhooks.DeliverAsync(userId, "early_access.granted", new
        {
            grantId            = grant.Id,
            amount             = grant.GrantedAmount,
            senderReference    = prediction.SenderReference,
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
