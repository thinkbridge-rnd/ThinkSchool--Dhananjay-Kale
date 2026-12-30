using QuotesApi.Abstractions.Messaging;
using QuotesApi.Middleware;
using QuotesApi.Models;

namespace QuotesApi.Messaging;

/// <summary>
/// Publishes stored outbox messages, one at a time. Several API instances can run it: the
/// store never gives one message to two of them while its lease is active. Delivery is at
/// least once. A message whose result could not be saved is sent again, with the same
/// message ID, so that consumers recognise the duplicate.
/// </summary>
public sealed class OutboxRelayService(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    ILogger<OutboxRelayService> logger) : BackgroundService
{
    /// <summary>
    /// Must be longer than one send (<see cref="ServiceBusMessagePublisher.SendTimeout"/>)
    /// and one update (<see cref="UpdateTimeout"/>) together.
    /// </summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    /// <summary>Limits saving the result of a send, which shutdown does not cancel.</summary>
    private static readonly TimeSpan UpdateTimeout = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Wait after every cycle that did not publish a message, whether nothing was due or
    /// something failed. Tests change it.
    /// </summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>5, 10, 20, 40, 80, 160 and then 300 seconds.</summary>
    public static TimeSpan GetRetryDelay(int failedAttempts)
    {
        var seconds = FirstRetryDelay.TotalSeconds * Math.Pow(2, Math.Clamp(failedAttempts, 0, 10));
        return TimeSpan.FromSeconds(Math.Min(seconds, MaxRetryDelay.TotalSeconds));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // ApplicationStopping fires before stoppingToken, which gives a running send more
        // time to stop.
        using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(
            stoppingToken, lifetime.ApplicationStopping);

        logger.LogInformation("Outbox relay started");

        try
        {
            while (true)
            {
                if (!await TryPublishNextAsync(shutdown.Token))
                {
                    await Task.Delay(PollInterval, shutdown.Token);
                }
            }
        }
        catch (Exception) when (shutdown.IsCancellationRequested)
        {
            // Normal shutdown. A message that was being sent is sent again after its lease.
        }

        logger.LogInformation("Outbox relay stopped");
    }

    /// <summary>
    /// Returns true when a message was published and the next one can follow at once. Only
    /// shutdown makes it throw: any other exception would stop the whole host.
    /// </summary>
    private async Task<bool> TryPublishNextAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();

            // Resolved before the claim, so that a client that cannot be created does not
            // cost the message an attempt.
            var publisher = scope.ServiceProvider.GetRequiredService<IOutboxPublisher>();
            var store = scope.ServiceProvider.GetRequiredService<IOutboxStore>();

            var claimed = await store.ClaimAsync(maxMessages: 1, Lease, cancellationToken);
            return claimed.Count > 0 && await RelayAsync(claimed[0], publisher, store, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(
                exception, "The outbox relay could not claim a message; next attempt in {PollInterval}", PollInterval);
            return false;
        }
    }

    private async Task<bool> RelayAsync(
        OutboxMessage message,
        IOutboxPublisher publisher,
        IOutboxStore store,
        CancellationToken cancellationToken)
    {
        // Restores the correlation ID of the request that created the event.
        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            [CorrelationIdLoggingMiddleware.CorrelationIdPropertyName] = message.CorrelationId
        });

        var lockId = message.LockId!.Value; // always set on a claimed message

        if (await PublishAsync(message, publisher, cancellationToken))
        {
            return await UpdateAsync(
                message, "mark as published", token => store.MarkPublishedAsync(message.Id, lockId, token));
        }

        var delay = GetRetryDelay(message.AttemptCount);
        if (await UpdateAsync(
            message, "reschedule", token => store.RescheduleAsync(message.Id, lockId, delay, token)))
        {
            logger.LogWarning(
                "Outbox message {OutboxId} ({MessageId}) was not published (failed attempt {FailedAttempts}); " +
                "next attempt in {RetryDelay}",
                message.Id, message.MessageId, message.AttemptCount + 1, delay);
        }

        return false;
    }

    private async Task<bool> PublishAsync(
        OutboxMessage message, IOutboxPublisher publisher, CancellationToken cancellationToken)
    {
        try
        {
            return await publisher.PublishOutboxMessageAsync(
                message.EventType,
                message.Payload,
                message.MessageId.ToString(),
                message.CorrelationId,
                cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(
                exception, "Publishing outbox message {OutboxId} ({MessageId}) failed", message.Id, message.MessageId);
            return false;
        }
    }

    /// <summary>
    /// Saves the result of a send, also during shutdown. Returns false when it was not
    /// saved. Nothing is lost then: the message is sent again after its lease.
    /// </summary>
    private async Task<bool> UpdateAsync(
        OutboxMessage message, string action, Func<CancellationToken, Task<bool>> update)
    {
        using var timeout = new CancellationTokenSource(UpdateTimeout);

        try
        {
            if (await update(timeout.Token))
            {
                return true;
            }

            logger.LogWarning(
                "Could not {Action} outbox message {OutboxId} ({MessageId}): its claim was lost to another relay",
                action, message.Id, message.MessageId);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Could not {Action} outbox message {OutboxId} ({MessageId}); it will be sent again after its lease",
                action, message.Id, message.MessageId);
        }

        return false;
    }
}
