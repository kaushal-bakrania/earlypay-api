namespace EarlyPayAPI.Services;

public interface IWebhookDeliveryService
{
    /// <summary>
    /// Deliver a webhook event to all subscribers registered for that event type.
    /// Retries up to 3 times with exponential back-off on failure.
    /// </summary>
    Task DeliverAsync(Guid userId, string eventName, object payload);
}
