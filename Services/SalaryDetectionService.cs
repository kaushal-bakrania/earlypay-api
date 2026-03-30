using EarlyPayAPI.Data;
using EarlyPayAPI.DTOs.Salary;
using EarlyPayAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace EarlyPayAPI.Services;

/// <summary>
/// Analyses the last 6 months of settled credit transactions, groups them by SenderReference,
/// and scores each sender across four dimensions:
///   - Amount consistency  (35%) — how stable the payment amounts are
///   - Day consistency     (30%) — how regular the day-of-month is
///   - Frequency           (20%) — how close the gap between payments is to 30 days
///   - Occurrence count    (15%) — how many historical payments exist (caps at 6)
///
/// Senders scoring above 0.75 get a prediction saved.
/// Scores above 0.85 within 3 days of the predicted date are eligible for early access.
/// </summary>
public class SalaryDetectionService(AppDbContext db) : ISalaryDetectionService
{
    private const int    MinOccurrences      = 2;
    private const double PredictionThreshold = 0.75;
    public  const double EarlyAccessThreshold = 0.85;

    // Weights must sum to 1.0
    private const double WeightAmount     = 0.35;
    private const double WeightDay        = 0.30;
    private const double WeightFrequency  = 0.20;
    private const double WeightOccurrence = 0.15;

    public async Task<List<SalaryPredictionResponse>> AnalyseAndPredictAsync(Guid userId)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == userId)
            ?? throw new KeyNotFoundException("Account not found.");

        var cutoff = DateTime.UtcNow.AddMonths(-6);

        // Pending and reversed transactions are noise — only look at settled credits.
        var recentCredits = await db.Transactions
            .Where(t => t.AccountId == account.Id
                     && t.Type == TransactionType.Credit
                     && t.Status == TransactionStatus.Settled
                     && t.SenderReference != null
                     && t.CreatedAt >= cutoff)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync();

        var groups = recentCredits
            .GroupBy(t => t.SenderReference!)
            .Where(g => g.Count() >= MinOccurrences);

        var predictions = new List<SalaryPrediction>();

        foreach (var group in groups)
        {
            var payments = group.OrderBy(t => t.CreatedAt).ToList();
            var score    = ComputeConfidenceScore(payments);

            if (score < PredictionThreshold)
                continue;

            var (predictedAmount, predictedDate) = ProjectNextPayment(payments);

            // Upsert — refresh an existing Predicted record rather than creating duplicates.
            var existing = await db.SalaryPredictions.FirstOrDefaultAsync(sp =>
                sp.AccountId       == account.Id
             && sp.SenderReference == group.Key
             && sp.Status          == PredictionStatus.Predicted);

            if (existing is not null)
            {
                existing.PredictedAmount = predictedAmount;
                existing.PredictedDate   = predictedDate;
                existing.ConfidenceScore = score;
                predictions.Add(existing);
            }
            else
            {
                var prediction = new SalaryPrediction
                {
                    AccountId       = account.Id,
                    SenderReference = group.Key,
                    PredictedAmount = predictedAmount,
                    PredictedDate   = predictedDate,
                    ConfidenceScore = score,
                    Status          = PredictionStatus.Predicted
                };
                db.SalaryPredictions.Add(prediction);
                predictions.Add(prediction);
            }
        }

        await db.SaveChangesAsync();

        return predictions.Select(sp => ToResponse(sp)).ToList();
    }

    public async Task<List<SalaryPredictionResponse>> GetPredictionsAsync(Guid userId)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == userId)
            ?? throw new KeyNotFoundException("Account not found.");

        var predictions = await db.SalaryPredictions
            .Where(sp => sp.AccountId == account.Id)
            .OrderByDescending(sp => sp.ConfidenceScore)
            .ToListAsync();

        return predictions.Select(sp => ToResponse(sp)).ToList();
    }

    /// <summary>
    /// Weighted average of four sub-scores, each in the range 0.0–1.0.
    /// </summary>
    private static double ComputeConfidenceScore(List<Transaction> payments)
    {
        var amounts = payments.Select(p => (double)p.Amount).ToList();
        var days    = payments.Select(p => (double)p.CreatedAt.Day).ToList();

        double amountScore     = ComputeAmountConsistencyScore(amounts);
        double dayScore        = ComputeDayConsistencyScore(days);
        double frequencyScore  = ComputeFrequencyScore(payments);
        double occurrenceScore = ComputeOccurrenceScore(payments.Count);

        return (amountScore     * WeightAmount)
             + (dayScore        * WeightDay)
             + (frequencyScore  * WeightFrequency)
             + (occurrenceScore * WeightOccurrence);
    }

    /// <summary>
    /// Uses coefficient of variation (stddev / mean). CV of 0 → score 1.0; CV ≥ 0.2 → score 0.0.
    /// </summary>
    private static double ComputeAmountConsistencyScore(List<double> amounts)
    {
        var mean = amounts.Average();
        if (mean == 0) return 0;

        var variance = amounts.Select(a => Math.Pow(a - mean, 2)).Average();
        var stddev   = Math.Sqrt(variance);
        var cv       = stddev / mean;

        return Math.Max(0, 1 - (cv / 0.2));
    }

    /// <summary>
    /// Standard deviation of the day-of-month. Stddev 0 → score 1.0; stddev ≥ 5 days → score 0.0.
    /// </summary>
    private static double ComputeDayConsistencyScore(List<double> days)
    {
        var mean     = days.Average();
        var variance = days.Select(d => Math.Pow(d - mean, 2)).Average();
        var stddev   = Math.Sqrt(variance);

        return Math.Max(0, 1 - (stddev / 5.0));
    }

    /// <summary>
    /// Scores how close the mean gap between payments is to 30 days.
    /// Exactly 30 days → 1.0; deviation of ≥ 10 days from that → 0.0.
    /// </summary>
    private static double ComputeFrequencyScore(List<Transaction> payments)
    {
        if (payments.Count < 2) return 0;

        var gaps = payments
            .Zip(payments.Skip(1), (a, b) => (b.CreatedAt - a.CreatedAt).TotalDays)
            .ToList();

        var deviationFromMonthly = Math.Abs(gaps.Average() - 30);

        return Math.Max(0, 1 - (deviationFromMonthly / 10.0));
    }

    /// <summary>
    /// More historical payments means more confidence. Caps at 6 payments → 1.0.
    /// </summary>
    private static double ComputeOccurrenceScore(int count)
    {
        return Math.Min(1.0, count / 6.0);
    }

    /// <summary>
    /// Predicted amount is the median of past amounts (resistant to outliers).
    /// Predicted date is the last payment date plus the mean interval.
    /// </summary>
    private static (decimal amount, DateTime date) ProjectNextPayment(List<Transaction> payments)
    {
        var sorted       = payments.Select(p => p.Amount).OrderBy(a => a).ToList();
        var medianAmount = sorted[sorted.Count / 2];

        var meanGap       = payments
            .Zip(payments.Skip(1), (a, b) => (b.CreatedAt - a.CreatedAt).TotalDays)
            .Average();
        var predictedDate = payments.Last().CreatedAt.AddDays(meanGap);

        return (medianAmount, predictedDate);
    }

    private static SalaryPredictionResponse ToResponse(SalaryPrediction sp)
    {
        var daysUntilPredicted  = (sp.PredictedDate - DateTime.UtcNow).TotalDays;
        var earlyAccessEligible = sp.ConfidenceScore >= EarlyAccessThreshold
                               && daysUntilPredicted is >= 0 and <= 3;

        return new SalaryPredictionResponse
        {
            Id                  = sp.Id,
            AccountId           = sp.AccountId,
            SenderReference     = sp.SenderReference,
            PredictedAmount     = sp.PredictedAmount,
            PredictedDate       = sp.PredictedDate,
            ConfidenceScore     = Math.Round(sp.ConfidenceScore, 4),
            Status              = sp.Status,
            CreatedAt           = sp.CreatedAt,
            EarlyAccessEligible = earlyAccessEligible
        };
    }
}
