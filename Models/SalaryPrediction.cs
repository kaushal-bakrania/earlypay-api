namespace EarlyPayAPI.Models;

// Predicted — algorithm generated a prediction, waiting to be confirmed
// Confirmed — real salary arrived and matched the prediction
// Missed    — settlement deadline passed with no matching payment
public enum PredictionStatus { Predicted, Confirmed, Missed }

public class SalaryPrediction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public required string SenderReference { get; set; }
    public decimal PredictedAmount { get; set; }
    public DateTime PredictedDate { get; set; }

    // Composite score from 0.0 to 1.0 — early access requires this to exceed 0.85.
    public double ConfidenceScore { get; set; }

    public PredictionStatus Status { get; set; } = PredictionStatus.Predicted;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Account Account { get; set; } = null!;
    public EarlyAccessGrant? EarlyAccessGrant { get; set; }
}
