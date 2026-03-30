namespace EarlyPayAPI.Models;

public class WebhookSubscription
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public required string Url { get; set; }

    // JSON array of event names, e.g. ["salary.predicted", "early_access.granted"]
    public required string Events { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
}
