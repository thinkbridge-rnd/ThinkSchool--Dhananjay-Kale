using Azure.Messaging.ServiceBus;
using QuotesApi.Abstractions.Messaging;

namespace QuotesApi.Messaging;

public sealed class ServiceBusMessagePublisher(
    ServiceBusClient client,
    ServiceBusOptions options,
    ILogger<ServiceBusMessagePublisher> logger)
    : IQuoteEventPublisher, IPoisonMessagePublisher, IOutboxPublisher
{
    // One sender for all requests. The client closes it.
    private readonly ServiceBusSender _sender = client.CreateSender(options.TopicName);

    /// <summary>
    /// Limits how long a request waits. The SDK's own retries could take several minutes
    /// while Service Bus is unavailable. Tests shorten it.
    /// </summary>
    public TimeSpan SendTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>JSON that is cut off after the property name, so no parser can accept it.</summary>
    public static ReadOnlySpan<byte> PoisonBody => """{"schemaVersion":1,"quoteId":"""u8;

    public Task<bool> PublishAsync(
        QuotePublishedEvent quoteEvent,
        string messageId,
        string correlationId,
        CancellationToken cancellationToken) =>
        SendAsync(QuotePublishedEvent.Subject, quoteEvent.Serialize(), messageId, correlationId, cancellationToken);

    public Task<bool> PublishPoisonMessageAsync(
        string messageId,
        string correlationId,
        CancellationToken cancellationToken) =>
        SendAsync(QuotePublishedEvent.Subject, PoisonBody.ToArray(), messageId, correlationId, cancellationToken);

    public Task<bool> PublishOutboxMessageAsync(
        string eventType,
        byte[] payload,
        string messageId,
        string correlationId,
        CancellationToken cancellationToken) =>
        SendAsync(eventType, payload, messageId, correlationId, cancellationToken);

    private async Task<bool> SendAsync(
        string subject,
        byte[] body,
        string messageId,
        string correlationId,
        CancellationToken cancellationToken)
    {
        // The SDK resends this same object, so its retries keep the message ID.
        var message = new ServiceBusMessage(body)
        {
            MessageId = messageId,
            CorrelationId = correlationId,
            Subject = subject,
            ContentType = "application/json"
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SendTimeout);

        try
        {
            await _sender.SendMessageAsync(message, timeout.Token);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Covers outages, timeouts, sign-in failures and missing roles.
            logger.LogError(exception, "Message {MessageId} could not be published", messageId);
            return false;
        }

        logger.LogInformation("Message {MessageId} published", messageId);
        return true;
    }
}
