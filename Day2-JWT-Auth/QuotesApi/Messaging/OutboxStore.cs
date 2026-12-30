using Microsoft.EntityFrameworkCore;
using QuotesApi.Abstractions.Messaging;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Messaging;

/// <summary>
/// Every method is one SQL statement, and so atomic. All times come from the clock of SQL
/// Server, which every relay shares: with their own clocks, a relay that is ahead would
/// take over leases that have not expired.
/// </summary>
public sealed class OutboxStore(ApplicationDbContext dbContext) : IOutboxStore
{
    /// <summary>Limit for leases and delays.</summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(1);

    public async Task<IReadOnlyList<OutboxMessage>> ClaimAsync(
        int maxMessages, TimeSpan lease, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxMessages, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(lease, TimeSpan.FromMilliseconds(1));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(lease, MaxDuration);

        var lockId = Guid.NewGuid();
        var leaseMilliseconds = (int)lease.TotalMilliseconds;

        // UPDLOCK, ROWLOCK: locks each row while it is being checked, so only one relay can
        //   claim it.
        // READPAST: skips rows that another relay has locked instead of waiting for them.
        // READCOMMITTEDLOCK: SQL Server requires it for READPAST when read committed
        //   snapshot is on, which is the default in Azure SQL.
        // INDEX: reads the due rows in order and stops after the last one needed. Sorting
        //   the table instead would lock every row and hide them from the other relays.
        var claimed = await dbContext.OutboxMessages
            .FromSql($"""
                WITH due AS (
                    SELECT TOP ({maxMessages}) *
                    FROM [OutboxMessages] WITH (
                        UPDLOCK, ROWLOCK, READPAST, READCOMMITTEDLOCK,
                        INDEX ([IX_OutboxMessages_NextAttemptAt_Id]))
                    WHERE [PublishedAt] IS NULL
                        AND [NextAttemptAt] <= SYSUTCDATETIME()
                        AND ([LockedUntil] IS NULL OR [LockedUntil] <= SYSUTCDATETIME())
                    ORDER BY [NextAttemptAt], [Id]
                )
                UPDATE due
                SET [LockId] = {lockId},
                    [LockedUntil] = DATEADD(millisecond, {leaseMilliseconds}, SYSUTCDATETIME())
                OUTPUT inserted.*
                """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // OUTPUT does not guarantee an order.
        return [.. claimed.OrderBy(message => message.NextAttemptAt).ThenBy(message => message.Id)];
    }

    // An expired lease is accepted while no other relay has claimed the message: it has
    // been sent, and recording that avoids sending it again.
    public async Task<bool> MarkPublishedAsync(long id, Guid lockId, CancellationToken cancellationToken) =>
        await dbContext.Database.ExecuteSqlAsync($"""
            UPDATE [OutboxMessages]
            SET [PublishedAt] = SYSUTCDATETIME(),
                [LockId] = NULL,
                [LockedUntil] = NULL
            WHERE [Id] = {id} AND [LockId] = {lockId} AND [PublishedAt] IS NULL
            """, cancellationToken) == 1;

    public async Task<bool> RescheduleAsync(
        long id, Guid lockId, TimeSpan delay, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(delay, MaxDuration);

        var delayMilliseconds = (int)delay.TotalMilliseconds;

        return await dbContext.Database.ExecuteSqlAsync($"""
            UPDATE [OutboxMessages]
            SET [AttemptCount] = [AttemptCount] + 1,
                [NextAttemptAt] = DATEADD(millisecond, {delayMilliseconds}, SYSUTCDATETIME()),
                [LockId] = NULL,
                [LockedUntil] = NULL
            WHERE [Id] = {id} AND [LockId] = {lockId} AND [PublishedAt] IS NULL
            """, cancellationToken) == 1;
    }
}
