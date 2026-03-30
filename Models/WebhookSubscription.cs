using System.Text.Json;

namespace EarlyPayAPI.Models;

public class WebhookSubscription
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public required string Url { get; set; }

    // Stored as a JSON array of event names, e.g. ["salary.predicted", "early_access.granted", "early_access.settled"]
    // Using JsonDocument rather than List<string> keeps the column type as jsonb in Postgres
    public required string Events { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation
    public User User { get; set; } = null!;
}
