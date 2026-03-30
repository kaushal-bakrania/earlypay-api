using EarlyPayAPI.Data;
using EarlyPayAPI.DTOs.Transactions;
using EarlyPayAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace EarlyPayAPI.Services;

public class TransactionService(AppDbContext db) : ITransactionService
{
    public async Task<List<TransactionResponse>> GetTransactionsAsync(Guid userId, int page, int pageSize)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == userId)
            ?? throw new KeyNotFoundException("Account not found.");

        return await db.Transactions
            .Where(t => t.AccountId == account.Id)
            .OrderByDescending(t => t.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(t => ToResponse(t))
            .ToListAsync();
    }

    public async Task<TransactionResponse> CreateTransactionAsync(Guid userId, CreateTransactionRequest request)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == userId)
            ?? throw new KeyNotFoundException("Account not found.");

        var transaction = new Transaction
        {
            AccountId       = account.Id,
            Amount          = request.Amount,
            Type            = request.Type,
            Status          = TransactionStatus.Settled,
            SenderReference = request.SenderReference,
            Description     = request.Description
        };

        // Update balances: credits increase both Balance and AvailableBalance;
        // debits decrease both. This is the settled-payment path.
        // Early access grants use a separate code path that only touches AvailableBalance
        // until the real salary arrives and confirms (at which point Balance catches up).
        if (request.Type == TransactionType.Credit)
        {
            account.Balance          += request.Amount;
            account.AvailableBalance += request.Amount;
        }
        else
        {
            if (account.AvailableBalance < request.Amount)
                throw new InvalidOperationException("Insufficient funds.");

            account.Balance          -= request.Amount;
            account.AvailableBalance -= request.Amount;
        }

        db.Transactions.Add(transaction);
        await db.SaveChangesAsync();

        return ToResponse(transaction);
    }

    private static TransactionResponse ToResponse(Transaction t) => new()
    {
        Id              = t.Id,
        AccountId       = t.AccountId,
        Amount          = t.Amount,
        Type            = t.Type,
        Status          = t.Status,
        SenderReference = t.SenderReference,
        Description     = t.Description,
        CreatedAt       = t.CreatedAt
    };
}
