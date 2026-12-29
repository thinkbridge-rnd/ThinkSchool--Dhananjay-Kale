using System.Security.Cryptography;
using Azure.Messaging.ServiceBus;
using QuotesApi.Abstractions.Messaging;
using QuotesApi.Middleware;
using QuotesApi.Models;

namespace QuotesApi.Messaging;

/// <summary>
/// Processes one received message and settles it: complete after success, dead-letter a
/// message that can never succeed, abandon anything else so that it is redelivered.
/// </summary>
public sealed class QuoteEventMessageProcessor(
    IServiceScopeFactory scopeFactory,
    ILogger<QuoteEventMessageProcessor> logger)
{
    /// <summary>
    /// The max delivery count of both subscriptions (see the README). Used only to choose
    /// the log text: Service Bus counts deliveries and dead-letters the message itself.
    /// </summary>
    private const int MaxDeliveryCount = 10;

    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>Settling is not cancelled by shutdown, but it must not delay it for long.</summary>
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(5);

    public async Task ProcessAsync(ProcessMessageEventArgs args, string consumerName)
    {
        var message = args.Message;

        // Restores the correlation ID of the request that published the message.
        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            [CorrelationIdLoggingMiddleware.CorrelationIdPropertyName] = message.CorrelationId ?? string.Empty
        });

        try
        {
            var outcome = await HandleAsync(message, consumerName, args.CancellationToken);

            if (outcome == MessageProcessingOutcome.PayloadConflict)
            {
                throw new PoisonMessageException(
                    PoisonMessageException.MessageIdPayloadConflict,
                    "This message ID was already processed with a different payload.");
            }

            logger.LogInformation(
                "Message {MessageId} for {ConsumerName} on {ProcessorName}: {Outcome} (delivery {DeliveryCount})",
                message.MessageId, consumerName, args.Identifier, outcome, message.DeliveryCount);
        }
        catch (PoisonMessageException exception)
        {
            logger.LogWarning(
                "Message {MessageId} for {ConsumerName} is dead-lettered: {Reason}",
                message.MessageId, consumerName, exception.Reason);

            await SettleAsync(message, consumerName, "dead-letter", token => args.DeadLetterMessageAsync(
                message, exception.Reason, exception.Description, token));
            return;
        }
        catch (OperationCanceledException) when (args.CancellationToken.IsCancellationRequested)
        {
            logger.LogInformation(
                "Message {MessageId} for {ConsumerName} was interrupted by shutdown and will be redelivered",
                message.MessageId, consumerName);

            await AbandonAsync(args, consumerName);
            return;
        }
        catch (Exception exception)
        {
            if (message.DeliveryCount >= MaxDeliveryCount)
            {
                logger.LogError(
                    exception,
                    "Message {MessageId} for {ConsumerName} failed (delivery {DeliveryCount}): the maximum " +
                    "delivery count is reached and Service Bus will dead-letter it",
                    message.MessageId, consumerName, message.DeliveryCount);
            }
            else
            {
                logger.LogError(
                    exception,
                    "Message {MessageId} for {ConsumerName} failed (delivery {DeliveryCount}) and will be retried",
                    message.MessageId, consumerName, message.DeliveryCount);
            }

            // Abandoned messages are redelivered at once. Without a delay, a short outage
            // would use up every delivery and dead-letter a healthy message.
            await DelayRetryAsync(message.DeliveryCount, args.CancellationToken);
            await AbandonAsync(args, consumerName);
            return;
        }

        // If this fails, the message is redelivered and recognised as a duplicate.
        await SettleAsync(message, consumerName, "complete", token => args.CompleteMessageAsync(message, token));
    }

    private async Task<MessageProcessingOutcome> HandleAsync(
        ServiceBusReceivedMessage message,
        string consumerName,
        CancellationToken cancellationToken)
    {
        ValidateMessageId(message.MessageId);

        var body = message.Body.ToMemory();
        var quoteEvent = QuotePublishedEvent.Parse(body.Span);
        var payloadHash = SHA256.HashData(body.Span);

        // The handler shares this scope's DbContext, and so the processor's transaction.
        await using var scope = scopeFactory.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredKeyedService<IQuoteEventHandler>(consumerName);

        return await scope.ServiceProvider.GetRequiredService<IIdempotentMessageProcessor>().ProcessAsync(
            consumerName,
            message.MessageId,
            payloadHash,
            token => handler.HandleAsync(quoteEvent, token),
            cancellationToken);
    }

    private static void ValidateMessageId(string? messageId)
    {
        // SQL Server ignores trailing spaces when it compares strings, so "a" and "a "
        // would count as the same ID.
        if (string.IsNullOrWhiteSpace(messageId)
            || messageId.Length > ProcessedMessage.MaxMessageIdLength
            || messageId.Trim().Length != messageId.Length)
        {
            throw new PoisonMessageException(
                PoisonMessageException.InvalidMessageId,
                $"The message ID must have 1 to {ProcessedMessage.MaxMessageIdLength} characters " +
                "and no leading or trailing spaces.");
        }
    }

    /// <summary>
    /// 1, 2, 4, 8, 16 and then 30 seconds. Lock renewal keeps the message locked meanwhile.
    /// </summary>
    public static TimeSpan GetRetryDelay(int deliveryCount)
    {
        var seconds = Math.Pow(2, Math.Clamp(deliveryCount - 1, 0, 10));
        return TimeSpan.FromSeconds(Math.Min(seconds, MaxRetryDelay.TotalSeconds));
    }

    private static async Task DelayRetryAsync(int deliveryCount, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(GetRetryDelay(deliveryCount), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Shutdown: abandon the message now.
        }
    }

    private Task AbandonAsync(ProcessMessageEventArgs args, string consumerName) =>
        SettleAsync(args.Message, consumerName, "abandon", token => args.AbandonMessageAsync(
            args.Message, cancellationToken: token));

    private async Task SettleAsync(
        ServiceBusReceivedMessage message,
        string consumerName,
        string action,
        Func<CancellationToken, Task> settle)
    {
        using var timeout = new CancellationTokenSource(SettleTimeout);

        try
        {
            await settle(timeout.Token);
        }
        catch (Exception exception)
        {
            // Nothing is lost: the lock expires and Service Bus delivers the message again.
            logger.LogWarning(
                exception,
                "Could not {Action} message {MessageId} for {ConsumerName}; it will be redelivered",
                action, message.MessageId, consumerName);
        }
    }
}
