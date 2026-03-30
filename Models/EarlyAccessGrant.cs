namespace EarlyPayAPI.Models;

// Active   = provisional credit has been applied to AvailableBalance, awaiting real salary
// Settled  = real salary arrived and matched — credit is now permanent (Balance updated)
// Reversed = salary didn't arrive by SettlementDeadline — provisional credit was rolled back
public enum GrantStatus { Active, Settled, Reversed }

public class EarlyAccessGrant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public Guid SalaryPredictionId { get; set; }

    public decimal GrantedAmount { get; set; }
    public DateTime GrantedAt { get; set; } = DateTime.UtcNow;

    // The hourly SettlementWorker reconciles against this deadline
    // Typically: PredictedDate + 2 business days
    public DateTime SettlementDeadline { get; set; }

    public GrantStatus Status { get; set; } = GrantStatus.Active;

    // Navigation
    public Account Account { get; set; } = null!;
    public SalaryPrediction SalaryPrediction { get; set; } = null!;
}
