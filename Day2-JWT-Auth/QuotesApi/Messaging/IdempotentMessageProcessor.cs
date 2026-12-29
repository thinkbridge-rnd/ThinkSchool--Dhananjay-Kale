using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Abstractions;
using QuotesApi.Abstractions.Messaging;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Messaging;

/// <summary>
/// Deduplicates by inserting the idempotency record before the handler runs. Service Bus
/// still delivers at least once; only the committed SQL effects happen once.
/// </summary>
public sealed class IdempotentMessageProcessor(
    ApplicationDbContext dbContext,
    IClock clock) : IIdempotentMessageProcessor
{
    /// <summary>Limits the commit, which shutdown does not cancel.</summary>
    private static readonly TimeSpan CommitTimeout = TimeSpan.FromSeconds(5);

    public async Task<MessageProcessingOutcome> ProcessAsync(
        string consumerName,
        string messageId,
        byte[] payloadHash,
        Func<CancellationToken, Task<string>> handler,
        CancellationToken cancellationToken)
    {
        // Disposing the transaction without a commit rolls back the claim and
        // everything the handler saved.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var processedMessage = new ProcessedMessage(
            consumerName, messageId, payloadHash, clock.UtcNow.UtcDateTime);
        dbContext.ProcessedMessages.Add(processedMessage);

        try
        {
            // The claim. If another consumer has inserted this key but not committed yet,
            // SQL Server makes this wait: it fails if the other one commits and succeeds
            // if it rolls back.
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // Only the claim is saved here, so a unique violation always means the message
            // was already processed. The same error from a handler is a real failure.
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();

            return await CompareWithProcessedAsync(consumerName, messageId, payloadHash, cancellationToken);
        }

        var result = await handler(cancellationToken);
        processedMessage.Complete(result, clock.UtcNow.UtcDateTime);

        // From here on the work finishes even during shutdown, within the timeout.
        cancellationToken.ThrowIfCancellationRequested();
        using var commitTimeout = new CancellationTokenSource(CommitTimeout);
        await dbContext.SaveChangesAsync(commitTimeout.Token);
        await transaction.CommitAsync(commitTimeout.Token);

        return MessageProcessingOutcome.Processed;
    }

    private async Task<MessageProcessingOutcome> CompareWithProcessedAsync(
        string consumerName,
        string messageId,
        byte[] payloadHash,
        CancellationToken cancellationToken)
    {
        // Throws if the record was removed in the meantime. The message is then retried.
        var processedHash = await dbContext.ProcessedMessages
            .Where(message => message.ConsumerName == consumerName && message.MessageId == messageId)
            .Select(message => message.PayloadHash)
            .SingleAsync(cancellationToken);

        return processedHash.AsSpan().SequenceEqual(payloadHash)
            ? MessageProcessingOutcome.Duplicate
            : MessageProcessingOutcome.PayloadConflict;
    }

    // 2601: duplicate key in a unique index. 2627: unique or primary key constraint.
    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
