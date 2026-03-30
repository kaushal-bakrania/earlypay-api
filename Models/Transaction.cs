namespace EarlyPayAPI.Models;

public enum TransactionType { Credit, Debit }

// Pending  — not yet settled (e.g. a provisional early-access credit)
// Settled  — confirmed and cleared
// Reversed — rolled back (e.g. salary didn't arrive by the deadline)
public enum TransactionStatus { Pending, Settled, Reversed }

public class Transaction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public decimal Amount { get; set; }
    public TransactionType Type { get; set; }
    public TransactionStatus Status { get; set; } = TransactionStatus.Settled;

    // The payer identifier — salary detection groups transactions by this field.
    public string? SenderReference { get; set; }
    public string? Description { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Account Account { get; set; } = null!;
}
