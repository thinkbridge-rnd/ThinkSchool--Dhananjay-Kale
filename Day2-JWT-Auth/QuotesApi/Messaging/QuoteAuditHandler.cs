using QuotesApi.Abstractions.Messaging;

namespace QuotesApi.Messaging;

/// <summary>Records which event was received. Uses only the message, not the quote.</summary>
public sealed class QuoteAuditHandler : IQuoteEventHandler
{
    public const string ConsumerName = "audit";

    public Task<string> HandleAsync(QuotePublishedEvent quoteEvent, CancellationToken cancellationToken) =>
        Task.FromResult(
            $"Publish event received for quote {quoteEvent.QuoteId} (schema version {quoteEvent.SchemaVersion})");
}
