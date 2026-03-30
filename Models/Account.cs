namespace EarlyPayAPI.Models;

public class Account
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    // Balance = the "true" settled balance (what's actually cleared)
    // AvailableBalance = what the user can spend right now, including provisional early-access credits
    // This is the double-entry ledger split: they diverge when early access is granted
    public decimal Balance { get; set; }
    public decimal AvailableBalance { get; set; }

    public bool EarlyAccessEnabled { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation properties
    public User User { get; set; } = null!;
    public ICollection<Transaction> Transactions { get; set; } = [];
    public ICollection<SalaryPrediction> SalaryPredictions { get; set; } = [];
    public ICollection<EarlyAccessGrant> EarlyAccessGrants { get; set; } = [];
}
