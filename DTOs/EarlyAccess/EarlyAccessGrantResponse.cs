using EarlyPayAPI.Models;

namespace EarlyPayAPI.DTOs.EarlyAccess;

public class EarlyAccessGrantResponse
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid SalaryPredictionId { get; set; }
    public decimal GrantedAmount { get; set; }
    public DateTime GrantedAt { get; set; }
    public DateTime SettlementDeadline { get; set; }
    public GrantStatus Status { get; set; }
    public string SenderReference { get; set; } = default!;
}
