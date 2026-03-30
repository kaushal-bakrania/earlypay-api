namespace EarlyPayAPI.Models;

public class Account
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    // Balance is what's actually cleared and settled.
    // AvailableBalance includes any provisional early-access credits on top.
    // They diverge when a grant is issued and re-converge when real salary arrives.
    public decimal Balance { get; set; }
    public decimal AvailableBalance { get; set; }

    public bool EarlyAccessEnabled { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
    public ICollection<Transaction> Transactions { get; set; } = [];
    public ICollection<SalaryPrediction> SalaryPredictions { get; set; } = [];
    public ICollection<EarlyAccessGrant> EarlyAccessGrants { get; set; } = [];
}
