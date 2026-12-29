using QuotesApi.Messaging;

namespace QuotesApi.Abstractions.Messaging;

public interface IQuoteEventPublisher
{
    /// <summary>
    /// Publishes the event to the topic. Returns false when Service Bus is disabled or
    /// the send failed. After a failed send the message may still have arrived, so a
    /// retry must use the same <paramref name="messageId"/>.
    /// </summary>
    Task<bool> PublishAsync(
        QuotePublishedEvent quoteEvent,
        string messageId,
        string correlationId,
        CancellationToken cancellationToken);
}
