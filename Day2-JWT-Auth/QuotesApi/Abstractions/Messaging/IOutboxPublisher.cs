namespace QuotesApi.Abstractions.Messaging;

/// <summary>Publishes a stored outbox message exactly as it was saved.</summary>
public interface IOutboxPublisher
{
    /// <summary>
    /// Sends <paramref name="payload"/> unchanged and returns true once Service Bus has
    /// accepted it. Returns false when Service Bus is disabled or the send failed. After a
    /// failed send the message may still have arrived, so a retry must use the same
    /// <paramref name="messageId"/> and the same payload.
    /// </summary>
    Task<bool> PublishOutboxMessageAsync(
        string eventType,
        byte[] payload,
        string messageId,
        string correlationId,
        CancellationToken cancellationToken);
}
