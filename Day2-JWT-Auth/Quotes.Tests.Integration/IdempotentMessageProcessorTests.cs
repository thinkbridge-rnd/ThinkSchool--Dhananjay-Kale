using System.Security.Cryptography;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Quotes.Tests.Integration.Support;
using QuotesApi.Abstractions.Messaging;
using QuotesApi.Data;
using QuotesApi.Messaging;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

/// <summary>
/// The idempotency transaction against real SQL Server, on a database of its own for
/// each test. Every call uses a new DbContext, as the consumers do.
/// </summary>
[Collection("SQL Server collection")]
public sealed class IdempotentMessageProcessorTests(MsSqlContainerFixture fixture) : IAsyncLifetime
{
    private const string Consumer = "audit";
    private const string MessageId = "message-1";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly byte[] HashA = SHA256.HashData("payload A"u8);
    private static readonly byte[] HashB = SHA256.HashData("payload B"u8);

    private readonly FakeClock _clock = new();
    private SecurityTestDatabase _database = null!;

    public async Task InitializeAsync() => _database = await SecurityTestDatabase.CreateAsync(fixture);

    public async Task DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task Process_InsertsTheClaimBeforeTheHandler_ThenStoresResultAndTime()
    {
        var claimedAt = _clock.UtcNow.UtcDateTime;
        ProcessedMessage? duringHandler = null;
        await using var context = _database.NewContext();

        var outcome = await new IdempotentMessageProcessor(context, _clock).ProcessAsync(
            Consumer,
            MessageId,
            HashA,
            async token =>
            {
                // Reads the row back from SQL Server, inside the same transaction.
                duringHandler = await context.ProcessedMessages.AsNoTracking().SingleAsync(token);
                _clock.Advance(TimeSpan.FromMinutes(3));
                return "the result";
            },
            CancellationToken.None);

        Assert.Equal(MessageProcessingOutcome.Processed, outcome);

        // The claim satisfies every NOT NULL column before a result exists.
        Assert.NotNull(duringHandler);
        Assert.Equal(string.Empty, duringHandler.Result);
        Assert.Equal(claimedAt, duringHandler.ProcessedAt);

        var stored = Assert.Single(await StoredAsync());
        Assert.Equal(Consumer, stored.ConsumerName);
        Assert.Equal(MessageId, stored.MessageId);
        Assert.Equal(HashA, stored.PayloadHash);
        Assert.Equal("the result", stored.Result);
        Assert.Equal(claimedAt.AddMinutes(3), stored.ProcessedAt); // when the handler finished
    }

    [Fact]
    public async Task SameMessage_ForTwoConsumers_IsProcessedByBoth()
    {
        Assert.Equal(MessageProcessingOutcome.Processed, await ProcessAsync("audit", result: "from audit"));
        Assert.Equal(MessageProcessingOutcome.Processed, await ProcessAsync("statistics", result: "from statistics"));

        Assert.Equal(
            [("audit", "from audit"), ("statistics", "from statistics")],
            (await StoredAsync()).Select(row => (row.ConsumerName, row.Result)));
    }

    [Theory]
    [InlineData(true, MessageProcessingOutcome.Duplicate)]
    [InlineData(false, MessageProcessingOutcome.PayloadConflict)]
    public async Task SameMessageIdAgain_DoesNotRunTheHandler_AndKeepsTheFirstRow(
        bool samePayload, MessageProcessingOutcome expected)
    {
        await ProcessAsync(result: "first");
        var firstProcessedAt = _clock.UtcNow.UtcDateTime;
        _clock.Advance(TimeSpan.FromHours(1));
        var handlerRan = false;

        var outcome = await ProcessAsync(hash: samePayload ? HashA : HashB, handler: _ =>
        {
            handlerRan = true;
            return Task.FromResult("second");
        });

        Assert.Equal(expected, outcome);
        Assert.False(handlerRan);
        var stored = Assert.Single(await StoredAsync());
        Assert.Equal("first", stored.Result);
        Assert.Equal(HashA, stored.PayloadHash);
        Assert.Equal(firstProcessedAt, stored.ProcessedAt);
    }

    [Theory]
    [InlineData(true, MessageProcessingOutcome.Duplicate)]
    [InlineData(false, MessageProcessingOutcome.PayloadConflict)]
    public async Task ConcurrentDelivery_WaitsForTheFirstTransaction_AndDoesNotRepeatItsWork(
        bool samePayload, MessageProcessingOutcome expected)
    {
        var release = NewSignal();
        var first = await StartBlockedAsync(release, "first");
        var secondRan = false;

        var second = ProcessAsync(hash: samePayload ? HashA : HashB, handler: _ =>
        {
            secondRan = true;
            return Task.FromResult("second");
        });
        await WaitUntilABlockedSessionExistsAsync();
        Assert.False(second.IsCompleted);

        release.SetResult();

        Assert.Equal(MessageProcessingOutcome.Processed, await first.WaitAsync(Timeout));
        Assert.Equal(expected, await second.WaitAsync(Timeout));
        Assert.False(secondRan);
        Assert.Equal("first", Assert.Single(await StoredAsync()).Result);
    }

    [Fact]
    public async Task ConcurrentDelivery_WhenTheFirstFails_TheSecondDoesTheWork()
    {
        var release = NewSignal();
        var first = await StartBlockedAsync(release, "first");
        var second = ProcessAsync(result: "second");
        await WaitUntilABlockedSessionExistsAsync();

        release.SetException(new InvalidOperationException("handler failed"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => first.WaitAsync(Timeout));
        Assert.Equal(MessageProcessingOutcome.Processed, await second.WaitAsync(Timeout));
        Assert.Equal("second", Assert.Single(await StoredAsync()).Result);
    }

    [Fact]
    public async Task ManyParallelDeliveries_CommitTheEffectOnce()
    {
        var handlerCalls = 0;

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(async () =>
        {
            await using var context = _database.NewContext();
            return await new IdempotentMessageProcessor(context, _clock).ProcessAsync(
                Consumer,
                MessageId,
                HashA,
                async token =>
                {
                    Interlocked.Increment(ref handlerCalls);
                    context.Quotes.Add(Quote.Create("Author", "Written by the handler").Value);
                    await context.SaveChangesAsync(token);
                    return "done";
                },
                CancellationToken.None);
        }))).WaitAsync(Timeout);

        Assert.Equal(1, handlerCalls);
        Assert.Single(outcomes, MessageProcessingOutcome.Processed);
        Assert.Equal(9, outcomes.Count(outcome => outcome == MessageProcessingOutcome.Duplicate));
        Assert.Single(await StoredAsync());
        Assert.Equal(1, await CountQuotesAsync());
    }

    [Fact]
    public async Task HandlerFails_RollsBackTheClaimAndItsChanges_AndARetrySucceeds()
    {
        await using (var context = _database.NewContext())
        {
            await Assert.ThrowsAsync<TimeoutException>(() =>
                new IdempotentMessageProcessor(context, _clock).ProcessAsync(
                    Consumer,
                    MessageId,
                    HashA,
                    async token =>
                    {
                        context.Quotes.Add(Quote.Create("Author", "Must be rolled back").Value);
                        await context.SaveChangesAsync(token);
                        throw new TimeoutException("handler failed");
                    },
                    CancellationToken.None));
        }

        Assert.Empty(await StoredAsync());
        Assert.Equal(0, await CountQuotesAsync());

        Assert.Equal(MessageProcessingOutcome.Processed, await ProcessAsync(result: "retry"));
        Assert.Equal("retry", Assert.Single(await StoredAsync()).Result);
    }

    [Fact]
    public async Task UniqueViolationInTheHandler_IsAFailureAndNotADuplicate()
    {
        await _database.AddUserAsync("taken@example.com");

        await using (var context = _database.NewContext())
        {
            var exception = await Assert.ThrowsAsync<DbUpdateException>(() =>
                new IdempotentMessageProcessor(context, _clock).ProcessAsync(
                    Consumer,
                    MessageId,
                    HashA,
                    async token =>
                    {
                        context.Users.Add(new User("taken@example.com", "not-a-real-bcrypt-hash"));
                        await context.SaveChangesAsync(token);
                        return "unreachable";
                    },
                    CancellationToken.None));
            Assert.Equal(SqlServerErrors.DuplicateKeyInUniqueIndex, SqlServerErrors.NumberOf(exception));
        }

        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task CancelledBeforeTheCommit_LeavesNoRow()
    {
        using var shutdown = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProcessAsync(
            handler: _ =>
            {
                shutdown.Cancel(); // the handler itself still finishes
                return Task.FromResult("result");
            },
            cancellationToken: shutdown.Token));

        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task RedeliveryAfterCommit_WhenCompletionFailed_CompletesWithoutRepeatingTheWork()
    {
        var handler = Substitute.For<IQuoteEventHandler>();
        handler.HandleAsync(default!, default).ReturnsForAnyArgs("the result");
        await using var services = new ServiceCollection()
            .AddScoped(_ => _database.NewContext())
            .AddScoped<IIdempotentMessageProcessor>(provider => new IdempotentMessageProcessor(
                provider.GetRequiredService<ApplicationDbContext>(), _clock))
            .AddKeyedScoped(Consumer, (_, _) => handler)
            .BuildServiceProvider(validateScopes: true);
        var processor = new QuoteEventMessageProcessor(
            services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<QuoteEventMessageProcessor>.Instance);

        // First delivery: the SQL commit succeeds, but Service Bus does not get the completion.
        var firstReceiver = Substitute.For<ServiceBusReceiver>();
        firstReceiver.CompleteMessageAsync(default!, default).ThrowsAsyncForAnyArgs(
            new ServiceBusException("connection lost", ServiceBusFailureReason.ServiceCommunicationProblem));
        await processor.ProcessAsync(Delivery(firstReceiver, deliveryCount: 1), Consumer);
        var committed = Assert.Single(await StoredAsync());

        // The lock expires and Service Bus delivers the same message again.
        _clock.Advance(TimeSpan.FromMinutes(1));
        var secondReceiver = Substitute.For<ServiceBusReceiver>();
        await processor.ProcessAsync(Delivery(secondReceiver, deliveryCount: 2), Consumer);

        await handler.ReceivedWithAnyArgs(1).HandleAsync(default!, default);
        await secondReceiver.ReceivedWithAnyArgs(1).CompleteMessageAsync(default!, default);
        Assert.Single(secondReceiver.ReceivedCalls());
        var stored = Assert.Single(await StoredAsync());
        Assert.Equal((committed.Id, committed.ProcessedAt), (stored.Id, stored.ProcessedAt));
    }

    [Fact]
    public async Task MessageId_HasABinaryCollation_SoCaseMatters()
    {
        await using (var context = _database.NewContext())
        {
            Assert.Equal("Latin1_General_100_BIN2", await context.Database.SqlQuery<string>($"""
                SELECT collation_name AS Value FROM sys.columns
                WHERE object_id = OBJECT_ID('ProcessedMessages') AND name = 'MessageId'
                """).SingleAsync());
        }

        Assert.Equal(MessageProcessingOutcome.Processed, await ProcessAsync(messageId: "abc"));
        Assert.Equal(MessageProcessingOutcome.Processed, await ProcessAsync(messageId: "ABC"));
        Assert.Equal(2, (await StoredAsync()).Count);
    }

    private async Task<MessageProcessingOutcome> ProcessAsync(
        string consumer = Consumer,
        string messageId = MessageId,
        byte[]? hash = null,
        string result = "result",
        Func<CancellationToken, Task<string>>? handler = null,
        CancellationToken cancellationToken = default)
    {
        await using var context = _database.NewContext();
        return await new IdempotentMessageProcessor(context, _clock).ProcessAsync(
            consumer, messageId, hash ?? HashA, handler ?? (_ => Task.FromResult(result)), cancellationToken);
    }

    /// <summary>Starts a delivery that holds its uncommitted claim until it is released.</summary>
    private async Task<Task<MessageProcessingOutcome>> StartBlockedAsync(TaskCompletionSource release, string result)
    {
        var claimed = NewSignal();
        var processing = ProcessAsync(handler: async _ =>
        {
            claimed.SetResult();
            await release.Task;
            return result;
        });
        await claimed.Task.WaitAsync(Timeout);
        return processing;
    }

    /// <summary>Waits until SQL Server itself reports that a session waits for another one.</summary>
    private async Task WaitUntilABlockedSessionExistsAsync()
    {
        await using var context = _database.NewContext();
        var deadline = DateTime.UtcNow + Timeout;
        while (await context.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS Value FROM sys.dm_exec_requests
            WHERE blocking_session_id <> 0 AND database_id = DB_ID()
            """).SingleAsync() == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "The second insert did not wait for the first transaction.");
            await Task.Delay(20);
        }
    }

    private async Task<List<ProcessedMessage>> StoredAsync()
    {
        await using var context = _database.NewContext();
        return await context.ProcessedMessages.AsNoTracking().OrderBy(message => message.Id).ToListAsync();
    }

    private async Task<int> CountQuotesAsync()
    {
        await using var context = _database.NewContext();
        return await context.Quotes.CountAsync();
    }

    private static ProcessMessageEventArgs Delivery(ServiceBusReceiver receiver, int deliveryCount) =>
        new(
            ServiceBusModelFactory.ServiceBusReceivedMessage(
                BinaryData.FromBytes(QuotePublishedEvent.ForQuote(5).Serialize()),
                messageId: MessageId,
                deliveryCount: deliveryCount),
            receiver,
            "processor-1",
            CancellationToken.None);

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
