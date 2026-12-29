namespace QuotesApi.Abstractions.Messaging;

/// <summary>
/// Sends one fixed, malformed message to demonstrate the dead-letter queue.
/// Registered in Development only.
/// </summary>
public interface IPoisonMessagePublisher
{
    /// <summary>Returns false when Service Bus is disabled or the send failed.</summary>
    Task<bool> PublishPoisonMessageAsync(
        string messageId,
        string correlationId,
        CancellationToken cancellationToken);
}
