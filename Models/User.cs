namespace EarlyPayAPI.Models;

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Email { get; set; }
    public required string PasswordHash { get; set; }
    public required string FullName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation properties
    public Account? Account { get; set; }
    public ICollection<WebhookSubscription> WebhookSubscriptions { get; set; } = [];
}
