using EarlyPayAPI.Models;

namespace EarlyPayAPI.DTOs.Salary;

public class SalaryPredictionResponse
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string SenderReference { get; set; } = default!;
    public decimal PredictedAmount { get; set; }
    public DateTime PredictedDate { get; set; }

    /// <summary>0.0 – 1.0. Early access granted when this exceeds 0.85.</summary>
    public double ConfidenceScore { get; set; }

    public PredictionStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>True when confidence > 0.85 AND within 3 days of the predicted date.</summary>
    public bool EarlyAccessEligible { get; set; }
}
