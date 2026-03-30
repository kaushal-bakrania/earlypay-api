namespace EarlyPayAPI.DTOs.Accounts;

public class AccountResponse
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    // Balance = settled/cleared funds only
    // AvailableBalance = what the user can spend (includes any active early-access provisional credits)
    public decimal Balance { get; set; }
    public decimal AvailableBalance { get; set; }

    public bool EarlyAccessEnabled { get; set; }
    public DateTime CreatedAt { get; set; }
}
