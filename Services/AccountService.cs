using EarlyPayAPI.Data;
using EarlyPayAPI.DTOs.Accounts;
using Microsoft.EntityFrameworkCore;

namespace EarlyPayAPI.Services;

public class AccountService(AppDbContext db) : IAccountService
{
    public async Task<AccountResponse> GetAccountAsync(Guid userId)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == userId)
            ?? throw new KeyNotFoundException("Account not found.");

        return ToResponse(account);
    }

    public async Task<AccountResponse> ToggleEarlyAccessAsync(Guid userId, bool enabled)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == userId)
            ?? throw new KeyNotFoundException("Account not found.");

        account.EarlyAccessEnabled = enabled;
        await db.SaveChangesAsync();

        return ToResponse(account);
    }

    private static AccountResponse ToResponse(Models.Account a) => new()
    {
        Id                 = a.Id,
        UserId             = a.UserId,
        Balance            = a.Balance,
        AvailableBalance   = a.AvailableBalance,
        EarlyAccessEnabled = a.EarlyAccessEnabled,
        CreatedAt          = a.CreatedAt
    };
}
