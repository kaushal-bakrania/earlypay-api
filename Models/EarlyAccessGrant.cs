namespace EarlyPayAPI.Models;

// Active   — provisional credit applied to AvailableBalance, real salary not yet arrived
// Settled  — real salary matched, credit is now permanent
// Reversed — deadline passed with no salary, provisional credit was clawed back
public enum GrantStatus { Active, Settled, Reversed }

public class EarlyAccessGrant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public Guid SalaryPredictionId { get; set; }

    public decimal GrantedAmount { get; set; }
    public DateTime GrantedAt { get; set; } = DateTime.UtcNow;

    // If no matching salary arrives by this date, the SettlementWorker reverses the grant.
    public DateTime SettlementDeadline { get; set; }

    public GrantStatus Status { get; set; } = GrantStatus.Active;

    public Account Account { get; set; } = null!;
    public SalaryPrediction SalaryPrediction { get; set; } = null!;
}
