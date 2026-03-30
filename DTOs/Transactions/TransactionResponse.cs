using EarlyPayAPI.Models;

namespace EarlyPayAPI.DTOs.Transactions;

public class TransactionResponse
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public decimal Amount { get; set; }
    public TransactionType Type { get; set; }
    public TransactionStatus Status { get; set; }
    public string? SenderReference { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
}
