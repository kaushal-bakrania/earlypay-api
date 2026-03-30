using EarlyPayAPI.DTOs.Transactions;

namespace EarlyPayAPI.Services;

public interface ITransactionService
{
    Task<List<TransactionResponse>> GetTransactionsAsync(Guid userId, int page, int pageSize);
    Task<TransactionResponse> CreateTransactionAsync(Guid userId, CreateTransactionRequest request);
}
