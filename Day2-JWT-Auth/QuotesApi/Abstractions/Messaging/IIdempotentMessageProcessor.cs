namespace QuotesApi.Abstractions.Messaging;

public enum MessageProcessingOutcome
{
    /// <summary>The handler ran and its result was committed.</summary>
    Processed,

    /// <summary>This consumer already processed the same message. The handler did not run.</summary>
    Duplicate,

    /// <summary>
    /// This consumer already processed a different payload with the same message ID.
    /// The handler did not run.
    /// </summary>
    PayloadConflict
}

public interface IIdempotentMessageProcessor
{
    /// <summary>
    /// Runs <paramref name="handler"/> and stores its result and the idempotency record in
    /// one transaction, at most once per consumer and message ID.
    /// </summary>
    Task<MessageProcessingOutcome> ProcessAsync(
        string consumerName,
        string messageId,
        byte[] payloadHash,
        Func<CancellationToken, Task<string>> handler,
        CancellationToken cancellationToken);
}
