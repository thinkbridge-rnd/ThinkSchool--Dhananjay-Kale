using QuotesApi.Messaging;

namespace QuotesApi.Abstractions.Messaging;

/// <summary>
/// The work one consumer does for a quote event. Registered as a keyed service, with
/// the consumer name as the key.
/// </summary>
public interface IQuoteEventHandler
{
    /// <summary>
    /// Returns the result to store with the idempotency record. It runs inside that
    /// record's transaction, so it may change the database but must not cause effects
    /// elsewhere: those would be repeated when the message is redelivered.
    /// </summary>
    Task<string> HandleAsync(QuotePublishedEvent quoteEvent, CancellationToken cancellationToken);
}
