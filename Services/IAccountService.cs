using EarlyPayAPI.DTOs.Accounts;

namespace EarlyPayAPI.Services;

public interface IAccountService
{
    Task<AccountResponse> GetAccountAsync(Guid userId);
    Task<AccountResponse> ToggleEarlyAccessAsync(Guid userId, bool enabled);
}
