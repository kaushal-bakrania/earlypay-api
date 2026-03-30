namespace EarlyPayAPI.Models;

// Predicted = algorithm has generated a prediction, awaiting confirmation
// Confirmed = the real salary payment arrived and matched
// Missed    = salary didn't arrive by the predicted date (settlement deadline passed)
public enum PredictionStatus { Predicted, Confirmed, Missed }

public class SalaryPrediction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }

    // The employer/payer identifier — the grouping key for salary detection
    public required string SenderReference { get; set; }

    public decimal PredictedAmount { get; set; }
    public DateTime PredictedDate { get; set; }

    // 0.0 – 1.0: composite score from amount consistency + day consistency + frequency + occurrence count
    // Early access is only granted when this exceeds 0.85
    public double ConfidenceScore { get; set; }

    public PredictionStatus Status { get; set; } = PredictionStatus.Predicted;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation
    public Account Account { get; set; } = null!;
    public EarlyAccessGrant? EarlyAccessGrant { get; set; }
}
