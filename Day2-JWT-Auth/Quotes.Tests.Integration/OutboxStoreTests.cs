using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Support;
using QuotesApi.Messaging;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

/// <summary>
/// Claims and leases on real SQL Server, on a database of its own for each test. The store
/// uses the clock of SQL Server, so tests move the times in the rows instead of a FakeClock.
/// </summary>
[Collection("SQL Server collection")]
public sealed class OutboxStoreTests(MsSqlContainerFixture fixture) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(1);

    private SecurityTestDatabase _database = null!;

    public async Task InitializeAsync() => _database = await SecurityTestDatabase.CreateAsync(fixture);

    public async Task DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task Claim_DueMessage_ReturnsItUnchangedAndStoresTheLease()
    {
        var added = await AddAsync();

        var claimed = Assert.Single(await ClaimAsync());

        Assert.Equal(added.Id, claimed.Id);
        Assert.Equal(added.MessageId, claimed.MessageId);
        Assert.Equal(added.EventType, claimed.EventType);
        Assert.Equal(added.Payload, claimed.Payload);
        Assert.Equal(added.CorrelationId, claimed.CorrelationId);
        Assert.NotNull(claimed.LockId);
        Assert.NotEqual(Guid.Empty, claimed.LockId.Value);

        var stored = await GetAsync(added.Id);
        Assert.Equal(claimed.LockId, stored.LockId);
        Assert.Equal(claimed.LockedUntil, stored.LockedUntil);
        Assert.Equal(await SqlServerNowAsync() + Lease, stored.LockedUntil!.Value, Tolerance);
        Assert.Equal(0, stored.AttemptCount);
        Assert.Null(stored.PublishedAt);
    }

    [Fact]
    public async Task Claim_ReturnsTheOldestDueMessagesFirst_UpToTheMaximum()
    {
        var newest = await AddAsync(dueIn: TimeSpan.FromHours(-1));
        var oldest = await AddAsync(dueIn: TimeSpan.FromHours(-3));
        var middle = await AddAsync(dueIn: TimeSpan.FromHours(-2));

        Assert.Equal([oldest.Id, middle.Id], (await ClaimAsync(maxMessages: 2)).Select(message => message.Id));
        Assert.Equal([newest.Id], (await ClaimAsync(maxMessages: 2)).Select(message => message.Id));
    }

    [Fact]
    public async Task Claim_BeforeNextAttemptAt_ReturnsNothing()
    {
        await AddAsync(dueIn: TimeSpan.FromHours(1));

        Assert.Empty(await ClaimAsync());
    }

    [Fact]
    public async Task Claim_WhileTheLeaseIsActive_ReturnsNothing()
    {
        await AddAsync();
        Assert.Single(await ClaimAsync());

        Assert.Empty(await ClaimAsync());
    }

    [Fact]
    public async Task Claim_AfterTheLeaseExpired_ReturnsItWithANewLock_AndTheOldLockIsRejected()
    {
        await AddAsync();
        var first = Assert.Single(await ClaimAsync());
        await ExpireLeaseAsync(first.Id);

        var second = Assert.Single(await ClaimAsync());

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.MessageId, second.MessageId);
        Assert.Equal(first.Payload, second.Payload);
        Assert.NotEqual(first.LockId, second.LockId);

        // The first relay finishes late. It must not touch the claim of the second one.
        Assert.False(await MarkPublishedAsync(first.Id, first.LockId!.Value));
        Assert.False(await RescheduleAsync(first.Id, first.LockId!.Value, TimeSpan.Zero));
        Assert.Equal(second.LockId, (await GetAsync(first.Id)).LockId);
        Assert.True(await MarkPublishedAsync(second.Id, second.LockId!.Value));
    }

    [Fact]
    public async Task MarkPublished_WithTheCurrentLock_StoresTheTime_AndTheMessageIsNeverClaimedAgain()
    {
        await AddAsync();
        var claimed = Assert.Single(await ClaimAsync());

        Assert.True(await MarkPublishedAsync(claimed.Id, claimed.LockId!.Value));

        var stored = await GetAsync(claimed.Id);
        Assert.Equal(await SqlServerNowAsync(), stored.PublishedAt!.Value, Tolerance);
        Assert.Null(stored.LockId);
        Assert.Null(stored.LockedUntil);
        Assert.Empty(await ClaimAsync());
        Assert.False(await MarkPublishedAsync(claimed.Id, claimed.LockId!.Value)); // already done
    }

    [Fact]
    public async Task MarkPublished_AfterTheLeaseExpiredButNobodyElseClaimed_StillSucceeds()
    {
        await AddAsync();
        var claimed = Assert.Single(await ClaimAsync());
        await ExpireLeaseAsync(claimed.Id);

        Assert.True(await MarkPublishedAsync(claimed.Id, claimed.LockId!.Value));
        Assert.Empty(await ClaimAsync());
    }

    [Fact]
    public async Task WrongLockId_ChangesNothing()
    {
        var unclaimed = await AddAsync(dueIn: TimeSpan.FromHours(1));
        await AddAsync();
        var claimed = Assert.Single(await ClaimAsync());

        foreach (var id in new[] { claimed.Id, unclaimed.Id })
        {
            Assert.False(await MarkPublishedAsync(id, Guid.NewGuid()));
            Assert.False(await RescheduleAsync(id, Guid.NewGuid(), TimeSpan.Zero));
        }

        var stored = await GetAsync(claimed.Id);
        Assert.Equal(claimed.LockId, stored.LockId);
        Assert.Equal(claimed.LockedUntil, stored.LockedUntil);
        Assert.Equal(claimed.NextAttemptAt, stored.NextAttemptAt);
        Assert.Equal(0, stored.AttemptCount);
        Assert.Null(stored.PublishedAt);
        Assert.Null((await GetAsync(unclaimed.Id)).PublishedAt);
    }

    [Fact]
    public async Task Reschedule_WithTheCurrentLock_CountsTheAttempt_AndDelaysTheMessage()
    {
        await AddAsync();
        var first = Assert.Single(await ClaimAsync());

        Assert.True(await RescheduleAsync(first.Id, first.LockId!.Value, TimeSpan.FromHours(1)));

        var stored = await GetAsync(first.Id);
        Assert.Equal(1, stored.AttemptCount);
        Assert.Equal(await SqlServerNowAsync() + TimeSpan.FromHours(1), stored.NextAttemptAt, Tolerance);
        Assert.Null(stored.LockId);
        Assert.Null(stored.LockedUntil);
        Assert.Null(stored.PublishedAt);
        Assert.Empty(await ClaimAsync());
    }

    [Fact]
    public async Task Reschedule_WithoutDelay_CanBeClaimedAtOnce_AndEveryFailureIsCounted()
    {
        var added = await AddAsync();

        for (var failures = 1; failures <= 3; failures++)
        {
            var claimed = Assert.Single(await ClaimAsync());
            Assert.Equal(added.MessageId, claimed.MessageId);
            Assert.Equal(added.Payload, claimed.Payload);
            Assert.True(await RescheduleAsync(claimed.Id, claimed.LockId!.Value, TimeSpan.Zero));
            Assert.Equal(failures, (await GetAsync(added.Id)).AttemptCount);
        }
    }

    /// <summary>The first claim stays uncommitted, so its row is locked while the second one runs.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the default in Azure SQL
    public async Task Claim_WhileAnotherClaimIsUncommitted_SkipsItsRowWithoutWaiting(bool readCommittedSnapshot)
    {
        await SetReadCommittedSnapshotAsync(readCommittedSnapshot);
        var older = await AddAsync(dueIn: TimeSpan.FromHours(-2));
        var newer = await AddAsync(dueIn: TimeSpan.FromHours(-1));

        await using var firstContext = _database.NewContext();
        await using var transaction = await firstContext.Database.BeginTransactionAsync();
        var first = await new OutboxStore(firstContext).ClaimAsync(1, Lease, CancellationToken.None);
        Assert.Equal(older.Id, Assert.Single(first).Id);

        using var timeout = new CancellationTokenSource(Timeout);
        Assert.Equal(newer.Id, Assert.Single(await ClaimAsync(cancellationToken: timeout.Token)).Id);
        Assert.Empty(await ClaimAsync(cancellationToken: timeout.Token));

        // A relay that dies before its claim is committed leaves the message to the others.
        await transaction.RollbackAsync();
        Assert.Equal(older.Id, Assert.Single(await ClaimAsync()).Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the default in Azure SQL
    public async Task ManyParallelWorkers_ClaimEveryMessageExactlyOnce(bool readCommittedSnapshot)
    {
        const int messageCount = 60;
        const int workerCount = 8;
        await SetReadCommittedSnapshotAsync(readCommittedSnapshot);
        await using (var context = _database.NewContext())
        {
            context.OutboxMessages.AddRange(
                Enumerable.Range(0, messageCount).Select(_ => NewMessage(TimeSpan.FromHours(-1))));
            await context.SaveChangesAsync();
        }

        var claimedCount = 0;
        using var timeout = new CancellationTokenSource(Timeout);
        using var allReady = new Barrier(workerCount);

        // A claim may be empty while the other workers hold the rows, so a worker stops only
        // when every message has been claimed.
        var claims = await Task.WhenAll(Enumerable.Range(0, workerCount).Select(_ => Task.Factory.StartNew(
            async () =>
            {
                allReady.SignalAndWait(timeout.Token);
                var ids = new List<long>();
                while (Volatile.Read(ref claimedCount) < messageCount)
                {
                    var claimed = await ClaimAsync(maxMessages: 3, cancellationToken: timeout.Token);
                    ids.AddRange(claimed.Select(message => message.Id));
                    Interlocked.Add(ref claimedCount, claimed.Count);
                }

                return ids;
            }, TaskCreationOptions.LongRunning).Unwrap()));

        var all = claims.SelectMany(ids => ids).ToList();
        Assert.Equal(messageCount, all.Count);
        Assert.Equal(messageCount, all.Distinct().Count());
        Assert.Empty(await ClaimAsync());
    }

    [Fact]
    public async Task InvalidArguments_AreRejected()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ClaimAsync(maxMessages: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ClaimAsync(lease: TimeSpan.Zero));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ClaimAsync(lease: TimeSpan.FromDays(2)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => RescheduleAsync(1, Guid.NewGuid(), TimeSpan.FromSeconds(-1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => RescheduleAsync(1, Guid.NewGuid(), TimeSpan.FromDays(2)));
    }

    // Every call uses a new DbContext, as separate relays do.
    private async Task<IReadOnlyList<OutboxMessage>> ClaimAsync(
        int maxMessages = 10, TimeSpan? lease = null, CancellationToken cancellationToken = default)
    {
        await using var context = _database.NewContext();
        return await new OutboxStore(context).ClaimAsync(maxMessages, lease ?? Lease, cancellationToken);
    }

    private async Task<bool> MarkPublishedAsync(long id, Guid lockId)
    {
        await using var context = _database.NewContext();
        return await new OutboxStore(context).MarkPublishedAsync(id, lockId, CancellationToken.None);
    }

    private async Task<bool> RescheduleAsync(long id, Guid lockId, TimeSpan delay)
    {
        await using var context = _database.NewContext();
        return await new OutboxStore(context).RescheduleAsync(id, lockId, delay, CancellationToken.None);
    }

    private async Task<OutboxMessage> AddAsync(TimeSpan? dueIn = null)
    {
        await using var context = _database.NewContext();
        var message = NewMessage(dueIn ?? TimeSpan.FromHours(-1));
        context.OutboxMessages.Add(message);
        await context.SaveChangesAsync();
        return message;
    }

    // A new message is due at the time when its event occurred.
    private static OutboxMessage NewMessage(TimeSpan dueIn) =>
        new(Guid.NewGuid(), QuotePublishedEvent.Subject, QuotePublishedEvent.ForQuote(5).Serialize(),
            "correlation-1", DateTime.UtcNow + dueIn);

    private async Task<OutboxMessage> GetAsync(long id)
    {
        await using var context = _database.NewContext();
        return await context.OutboxMessages.AsNoTracking().SingleAsync(message => message.Id == id);
    }

    private async Task ExpireLeaseAsync(long id)
    {
        await using var context = _database.NewContext();
        Assert.Equal(1, await context.Database.ExecuteSqlAsync($"""
            UPDATE [OutboxMessages] SET [LockedUntil] = DATEADD(second, -1, SYSUTCDATETIME()) WHERE [Id] = {id}
            """));
    }

    private async Task<DateTime> SqlServerNowAsync()
    {
        await using var context = _database.NewContext();
        return await context.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS Value").SingleAsync();
    }

    private async Task SetReadCommittedSnapshotAsync(bool enabled)
    {
        await using var context = _database.NewContext();
        await context.Database.ExecuteSqlRawAsync(enabled
            ? "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE"
            : "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT OFF WITH ROLLBACK IMMEDIATE");
        Assert.Equal(enabled, await context.Database.SqlQuery<bool>(
            $"SELECT is_read_committed_snapshot_on AS Value FROM sys.databases WHERE database_id = DB_ID()")
            .SingleAsync());
    }
}
