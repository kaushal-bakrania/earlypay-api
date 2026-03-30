using EarlyPayAPI.Data;
using EarlyPayAPI.DTOs.Salary;
using EarlyPayAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace EarlyPayAPI.Services;

/// <summary>
/// Core salary detection algorithm.
///
/// HOW IT WORKS (interview explanation):
/// 1. Pull the last 6 months of settled credit transactions for the account.
/// 2. Group by SenderReference (the payer identifier, e.g. "ACME CORP PAYROLL").
/// 3. For each group with ≥ 2 payments, compute a composite ConfidenceScore:
///    - AmountScore:    how consistent the payment amounts are (low CV = high score)
///    - DayScore:       how consistent the day-of-month is (low stddev = high score)
///    - FrequencyScore: whether the gap between payments is close to monthly (≈30 days)
///    - OccurrenceScore: more historical payments = higher score (caps at 6+)
///    Each sub-score is 0.0–1.0. The composite is a weighted average.
/// 4. If ConfidenceScore > 0.75, generate a SalaryPrediction record.
/// 5. If ConfidenceScore > 0.85 AND we're within 3 days of the predicted date,
///    the account is eligible for early access (handled by EarlyAccessService).
/// </summary>
public class SalaryDetectionService(AppDbContext db) : ISalaryDetectionService
{
    // Minimum number of historical payments needed to run the algorithm
    private const int MinOccurrences = 2;

    // Confidence thresholds
    private const double PredictionThreshold  = 0.75;
    public  const double EarlyAccessThreshold = 0.85;

    // Score weights (must sum to 1.0)
    private const double WeightAmount     = 0.35;
    private const double WeightDay        = 0.30;
    private const double WeightFrequency  = 0.20;
    private const double WeightOccurrence = 0.15;

    public async Task<List<SalaryPredictionResponse>> AnalyseAndPredictAsync(Guid userId)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == userId)
            ?? throw new KeyNotFoundException("Account not found.");

        var cutoff = DateTime.UtcNow.AddMonths(-6);

        // Only analyse settled credits — pending or reversed transactions are noise
        var recentCredits = await db.Transactions
            .Where(t => t.AccountId == account.Id
                     && t.Type == TransactionType.Credit
                     && t.Status == TransactionStatus.Settled
                     && t.SenderReference != null
                     && t.CreatedAt >= cutoff)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync();

        // Group by sender reference — each group is a potential recurring payment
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

            // Upsert: replace any existing Predicted-status prediction for this sender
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

    // ── Algorithm implementation ────────────────────────────────────────────────

    /// <summary>
    /// Computes a composite 0.0–1.0 confidence score from four weighted sub-scores.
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
    /// Amount consistency: uses coefficient of variation (stddev / mean).
    /// A CV of 0 means perfectly consistent amounts → score of 1.0.
    /// A CV of ≥ 0.2 (20% variation) → score of 0.0.
    /// </summary>
    private static double ComputeAmountConsistencyScore(List<double> amounts)
    {
        var mean = amounts.Average();
        if (mean == 0) return 0;

        var variance = amounts.Select(a => Math.Pow(a - mean, 2)).Average();
        var stddev   = Math.Sqrt(variance);
        var cv       = stddev / mean;

        // Map CV 0→0.2 linearly to score 1→0
        return Math.Max(0, 1 - (cv / 0.2));
    }

    /// <summary>
    /// Day-of-month consistency: low standard deviation in pay day → high score.
    /// Stddev of 0 days → 1.0; stddev of ≥ 5 days → 0.0.
    /// </summary>
    private static double ComputeDayConsistencyScore(List<double> days)
    {
        var mean     = days.Average();
        var variance = days.Select(d => Math.Pow(d - mean, 2)).Average();
        var stddev   = Math.Sqrt(variance);

        return Math.Max(0, 1 - (stddev / 5.0));
    }

    /// <summary>
    /// Frequency score: ideal gap between payments is ~30 days (monthly salary).
    /// A mean gap of 30 days → 1.0. Deviation of ≥ 10 days from ideal → 0.0.
    /// </summary>
    private static double ComputeFrequencyScore(List<Transaction> payments)
    {
        if (payments.Count < 2) return 0;

        var gaps = payments
            .Zip(payments.Skip(1), (a, b) => (b.CreatedAt - a.CreatedAt).TotalDays)
            .ToList();

        var meanGap = gaps.Average();

        // How far is the mean gap from the 30-day monthly ideal?
        var deviationFromMonthly = Math.Abs(meanGap - 30);

        return Math.Max(0, 1 - (deviationFromMonthly / 10.0));
    }

    /// <summary>
    /// Occurrence score: the more historical payments we've seen, the more confident we are.
    /// 2 payments → 0.33, 4 payments → 0.67, 6+ payments → 1.0.
    /// </summary>
    private static double ComputeOccurrenceScore(int count)
    {
        return Math.Min(1.0, count / 6.0);
    }

    /// <summary>
    /// Projects the next payment: amount is the median of historical amounts (resistant to outliers),
    /// date is the most recent payment date plus the mean gap between payments.
    /// </summary>
    private static (decimal amount, DateTime date) ProjectNextPayment(List<Transaction> payments)
    {
        var sorted      = payments.Select(p => p.Amount).OrderBy(a => a).ToList();
        var medianAmount = sorted[sorted.Count / 2];

        var gaps = payments
            .Zip(payments.Skip(1), (a, b) => (b.CreatedAt - a.CreatedAt).TotalDays)
            .Average();

        var predictedDate = payments.Last().CreatedAt.AddDays(gaps);

        return (medianAmount, predictedDate);
    }

    // ── Mapping ─────────────────────────────────────────────────────────────────

    private static SalaryPredictionResponse ToResponse(SalaryPrediction sp)
    {
        var daysUntilPredicted = (sp.PredictedDate - DateTime.UtcNow).TotalDays;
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
