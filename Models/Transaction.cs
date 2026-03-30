namespace EarlyPayAPI.Models;

public enum TransactionType { Credit, Debit }

// Pending = received but not yet settled (e.g. early access provisional credit)
// Settled = confirmed, cleared payment
// Reversed = rolled back (e.g. salary didn't arrive by deadline)
public enum TransactionStatus { Pending, Settled, Reversed }

public class Transaction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }

    // Positive value for both credits and debits — TransactionType tells you the direction
    public decimal Amount { get; set; }

    public TransactionType Type { get; set; }
    public TransactionStatus Status { get; set; } = TransactionStatus.Settled;

    // SenderReference groups transactions by payer — this is what salary detection clusters on
    // e.g. "ACME CORP PAYROLL" or "HMRC TAX CREDIT"
    public string? SenderReference { get; set; }
    public string? Description { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation
    public Account Account { get; set; } = null!;
}
