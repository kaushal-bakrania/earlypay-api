using System.Text;
using System.Text.Json;
using EarlyPayAPI.Data;
using Microsoft.EntityFrameworkCore;

namespace EarlyPayAPI.Services;

/// <summary>
/// Delivers webhook events to all subscribers registered for the given event type.
///
/// OUTBOX PATTERN AWARENESS:
/// In a production system (e.g. Monzo), you wouldn't call an HTTP endpoint inline —
/// you'd write the event to an outbox table in the same DB transaction as the domain
/// change, then have a separate worker drain the outbox. This guarantees at-least-once
/// delivery even if the app crashes mid-flight. Here we use a simpler fire-and-forget
/// approach with retries, which is appropriate for a portfolio project but worth
/// explaining in an interview as the known trade-off.
///
/// RETRY LOGIC:
/// Up to 3 attempts with exponential back-off: 1s → 2s → 4s.
/// A failed delivery is logged but does not throw — webhook delivery failure
/// must never roll back the domain operation that triggered it.
/// </summary>
public class WebhookDeliveryService(AppDbContext db, IHttpClientFactory httpClientFactory, ILogger<WebhookDeliveryService> logger)
    : IWebhookDeliveryService
{
    private const int MaxAttempts    = 3;
    private const int BaseDelayMs    = 1000;

    public async Task DeliverAsync(Guid userId, string eventName, object payload)
    {
        // Find all subscriptions for this user that include this event type
        var subscriptions = await db.WebhookSubscriptions
            .Where(ws => ws.UserId == userId)
            .ToListAsync();

        var matchingSubscriptions = subscriptions
            .Where(ws =>
            {
                var events = JsonSerializer.Deserialize<List<string>>(ws.Events) ?? [];
                return events.Contains(eventName);
            })
            .ToList();

        if (matchingSubscriptions.Count == 0)
            return;

        var envelope = new
        {
            @event    = eventName,
            timestamp = DateTime.UtcNow,
            data      = payload
        };

        var json    = JsonSerializer.Serialize(envelope);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var client = httpClientFactory.CreateClient("Webhooks");

        foreach (var subscription in matchingSubscriptions)
        {
            await DeliverWithRetryAsync(client, subscription.Url, content, eventName, subscription.Id);
        }
    }

    private async Task DeliverWithRetryAsync(
        HttpClient client,
        string url,
        StringContent content,
        string eventName,
        Guid subscriptionId)
    {
        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                var response = await client.PostAsync(url, content);

                if (response.IsSuccessStatusCode)
                {
                    logger.LogInformation(
                        "Webhook delivered: event={Event} subscription={SubscriptionId} attempt={Attempt}",
                        eventName, subscriptionId, attempt);
                    return;
                }

                logger.LogWarning(
                    "Webhook delivery failed: event={Event} subscription={SubscriptionId} attempt={Attempt} status={Status}",
                    eventName, subscriptionId, attempt, (int)response.StatusCode);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex,
                    "Webhook delivery exception: event={Event} subscription={SubscriptionId} attempt={Attempt}",
                    eventName, subscriptionId, attempt);
            }

            if (attempt < MaxAttempts)
            {
                // Exponential back-off: 1s, 2s, 4s
                var delay = BaseDelayMs * (int)Math.Pow(2, attempt - 1);
                await Task.Delay(delay);
            }
        }

        logger.LogError(
            "Webhook delivery permanently failed after {MaxAttempts} attempts: event={Event} subscription={SubscriptionId}",
            MaxAttempts, eventName, subscriptionId);
    }
}
