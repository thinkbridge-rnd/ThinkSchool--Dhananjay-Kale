using QuotesApi.Abstractions.Messaging;

namespace QuotesApi.Messaging;

/// <summary>Used when Service Bus is disabled: publishes nothing and reports that.</summary>
public sealed class DisabledMessagePublisher : IQuoteEventPublisher, IPoisonMessagePublisher, IOutboxPublisher
{
    public Task<bool> PublishAsync(
        QuotePublishedEvent quoteEvent,
        string messageId,
        string correlationId,
        CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> PublishPoisonMessageAsync(
        string messageId,
        string correlationId,
        CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> PublishOutboxMessageAsync(
        string eventType,
        byte[] payload,
        string messageId,
        string correlationId,
        CancellationToken cancellationToken) => Task.FromResult(false);
}
