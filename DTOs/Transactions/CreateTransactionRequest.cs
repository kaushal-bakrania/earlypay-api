using System.ComponentModel.DataAnnotations;
using EarlyPayAPI.Models;

namespace EarlyPayAPI.DTOs.Transactions;

public class CreateTransactionRequest
{
    [Required]
    [Range(0.01, double.MaxValue, ErrorMessage = "Amount must be greater than zero.")]
    public decimal Amount { get; set; }

    [Required]
    public TransactionType Type { get; set; }

    // e.g. "ACME CORP PAYROLL" — this is the field salary detection groups on
    [MaxLength(200)]
    public string? SenderReference { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }
}
