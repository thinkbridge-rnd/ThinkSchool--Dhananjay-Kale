using System.Collections.Concurrent;
using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Quotes.Tests.Integration.Support;
using QuotesApi.Abstractions.Messaging;
using QuotesApi.Data;
using QuotesApi.Messaging;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

/// <summary>
/// The one moment that the outbox cannot make atomic: Service Bus has accepted a message,
/// but the relay dies before it saves that. The message must be sent again, so it is not
/// lost, and the consumers must recognise it, so its effects are not repeated.
/// Two hosts, one after the other, stand for the crashed instance and its replacement.
/// </summary>
[Collection("SQL Server collection")]
public sealed class OutboxRelayCrashTests(MsSqlContainerFixture fixture) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>Calls of the real handlers, counted over both hosts.</summary>
    private readonly ConcurrentQueue<string> _handlerCalls = new();

    private SqlServerTestDatabase _database = null!;
    private IntegrationWebApplicationFactory _factory = null!;

    public async Task InitializeAsync()
    {
        _database = await SqlServerTestDatabase.CreateAsync(fixture);
        _factory = new IntegrationWebApplicationFactory(_database.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        _factory.Dispose();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task RelayCrashesAfterSendingButBeforeMarking_MessageIsSentAgain_AndProcessedOnce()
    {
        var firstTopic = new InMemoryServiceBusClient();
        var firstStore = new StoreLog();
        var sentBeforeCrash = -1;
        firstStore.BeforeMarkPublished = () =>
        {
            sentBeforeCrash = firstTopic.SentMessages.Count;
            throw new InvalidOperationException("Simulated crash: sent, but not marked as published.");
        };

        OutboxMessage afterCrash;
        List<ProcessedMessage> processedOnce;

        // ---- The first instance sends the message and crashes ----
        await using (var crashingApp = CreateApp(firstTopic, firstStore))
        {
            using var client = crashingApp.CreateClient();
            client.UseBearer((await client.LoginAsync()).AccessToken);
            var quote = await client.CreateQuoteAsync(text: "One two three");

            await firstStore.MarkPublishedCalled.Task.WaitAsync(Timeout);

            // Service Bus had accepted exactly this message before the crash...
            Assert.Equal(1, sentBeforeCrash);
            Assert.Equal(quote.Id, QuotePublishedEvent.Parse(firstTopic.SentMessages.Single().Body).QuoteId);

            // ...but the database does not know: the row is unpublished and still leased.
            afterCrash = await ReadOutboxMessageAsync(crashingApp);
            Assert.Null(afterCrash.PublishedAt);
            Assert.Equal(firstStore.Claims.Single().LockId, afterCrash.LockId);
            Assert.True(await IsLeaseActiveAsync(crashingApp));
            Assert.Equal(0, afterCrash.AttemptCount); // not treated as a failed send

            var receiver = Substitute.For<ServiceBusReceiver>();
            await firstTopic.DeliverToEverySubscriptionAsync(receiver);
            await AssertBothDeliveriesCompletedAsync(receiver);

            processedOnce = await ReadProcessedMessagesAsync(crashingApp);
            Assert.Equal(
                [
                    ("audit", $"Publish event received for quote {quote.Id} (schema version 1)"),
                    ("statistics", $"Quote {quote.Id}: 3 words, 13 characters")
                ],
                processedOnce.Select(row => (row.ConsumerName, row.Result)));
            Assert.Equal(["audit", "statistics"], _handlerCalls.Order());
        }

        // A processed message would now get another ProcessedAt. The lease does not depend on
        // this clock: it uses the time of SQL Server.
        _factory.Clock.Advance(TimeSpan.FromHours(1));

        await ExpireLeaseAsync(afterCrash.Id);

        // ---- A new instance recovers the message ----
        var secondTopic = new InMemoryServiceBusClient();
        var secondStore = new StoreLog();
        await using var recoveringApp = CreateApp(secondTopic, secondStore);
        _ = recoveringApp.Server; // starts the host
        await secondStore.MarkPublishedSucceeded.Task.WaitAsync(Timeout);

        // The same row, under a new lock, and this time it is marked.
        var firstClaim = Assert.Single(firstStore.Claims);
        var secondClaim = Assert.Single(secondStore.Claims);
        Assert.Equal(firstClaim.Id, secondClaim.Id);
        Assert.NotEqual(firstClaim.LockId, secondClaim.LockId);
        var recovered = await ReadOutboxMessageAsync(recoveringApp);
        Assert.Equal(afterCrash.Id, recovered.Id);
        Assert.NotNull(recovered.PublishedAt);
        Assert.Null(recovered.LockId);
        Assert.Null(recovered.LockedUntil);

        // Each instance sent the message once, and both times it was exactly the same.
        var firstSent = Assert.Single(firstTopic.SentMessages);
        var secondSent = Assert.Single(secondTopic.SentMessages);
        Assert.NotSame(firstSent, secondSent);
        Assert.Equal(afterCrash.MessageId.ToString(), firstSent.MessageId);
        Assert.Equal(firstSent.MessageId, secondSent.MessageId);
        Assert.Equal(afterCrash.Payload, firstSent.Body.ToArray());
        Assert.Equal(firstSent.Body.ToArray(), secondSent.Body.ToArray());
        Assert.Equal(afterCrash.CorrelationId, firstSent.CorrelationId);
        Assert.Equal(firstSent.CorrelationId, secondSent.CorrelationId);
        Assert.Equal("QuotePublished", firstSent.Subject);
        Assert.Equal(firstSent.Subject, secondSent.Subject);

        // Both consumers complete the duplicate without doing the work again.
        var duplicateReceiver = Substitute.For<ServiceBusReceiver>();
        await secondTopic.DeliverToEverySubscriptionAsync(duplicateReceiver);
        await AssertBothDeliveriesCompletedAsync(duplicateReceiver);

        Assert.Equal(1, _handlerCalls.Count(consumer => consumer == "audit"));
        Assert.Equal(1, _handlerCalls.Count(consumer => consumer == "statistics"));
        Assert.Equal(
            processedOnce.Select(Describe),
            (await ReadProcessedMessagesAsync(recoveringApp)).Select(Describe));
    }

    /// <summary>
    /// The real application with an in-memory topic. The store and the handlers are the real
    /// ones too, inside wrappers that record their calls.
    /// </summary>
    private WebApplicationFactory<global::Program> CreateApp(
        InMemoryServiceBusClient topic, StoreLog storeLog) =>
        _factory.WithWebHostBuilder(builder =>
        {
            builder.UseInMemoryServiceBus(topic);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IOutboxStore>();
                services.AddScoped<IOutboxStore>(provider => new ObservedOutboxStore(
                    ActivatorUtilities.CreateInstance<OutboxStore>(provider), storeLog));

                // The last registration of a key wins.
                services.AddKeyedScoped<IQuoteEventHandler>(QuoteAuditHandler.ConsumerName, (provider, _) =>
                    new CountedHandler(
                        ActivatorUtilities.CreateInstance<QuoteAuditHandler>(provider),
                        () => _handlerCalls.Enqueue(QuoteAuditHandler.ConsumerName)));
                services.AddKeyedScoped<IQuoteEventHandler>(QuoteStatisticsHandler.ConsumerName, (provider, _) =>
                    new CountedHandler(
                        ActivatorUtilities.CreateInstance<QuoteStatisticsHandler>(provider),
                        () => _handlerCalls.Enqueue(QuoteStatisticsHandler.ConsumerName)));
            });
        });

    /// <summary>Exactly one completion per consumer: nothing was dead-lettered or abandoned.</summary>
    private static async Task AssertBothDeliveriesCompletedAsync(ServiceBusReceiver receiver)
    {
        await receiver.ReceivedWithAnyArgs(2).CompleteMessageAsync(default!, default);
        Assert.Equal(2, receiver.ReceivedCalls().Count());
    }

    private static (long, string, string, string, string, DateTime) Describe(ProcessedMessage row) =>
        (row.Id, row.ConsumerName, row.MessageId, Convert.ToHexString(row.PayloadHash), row.Result, row.ProcessedAt);

    /// <summary>
    /// Moves the end of the lease into the past, on the clock of SQL Server. No application
    /// is running at this point, so the test uses a connection of its own.
    /// </summary>
    private async Task ExpireLeaseAsync(long id)
    {
        await using var connection = new SqlConnection(_database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE [OutboxMessages] SET [LockedUntil] = DATEADD(second, -1, SYSUTCDATETIME())
            WHERE [Id] = @id AND [PublishedAt] IS NULL AND [LockId] IS NOT NULL
            """;
        command.Parameters.AddWithValue("@id", id);
        Assert.Equal(1, await command.ExecuteNonQueryAsync()); // still unpublished and leased
    }

    private static Task<OutboxMessage> ReadOutboxMessageAsync(WebApplicationFactory<global::Program> app) =>
        ReadAsync(app, db => db.OutboxMessages.AsNoTracking().SingleAsync());

    private static Task<bool> IsLeaseActiveAsync(WebApplicationFactory<global::Program> app) =>
        ReadAsync(app, async db => await db.Database.SqlQuery<int>(
            $"SELECT COUNT(*) AS Value FROM [OutboxMessages] WHERE [LockedUntil] > SYSUTCDATETIME()")
            .SingleAsync() == 1);

    private static Task<List<ProcessedMessage>> ReadProcessedMessagesAsync(
        WebApplicationFactory<global::Program> app) =>
        ReadAsync(app, db => db.ProcessedMessages.AsNoTracking()
            .OrderBy(message => message.ConsumerName).ToListAsync());

    // A new DbContext for every read, so it sees only what was committed.
    private static async Task<T> ReadAsync<T>(
        WebApplicationFactory<global::Program> app, Func<ApplicationDbContext, Task<T>> read)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    /// <summary>What one application instance asked of its store.</summary>
    private sealed class StoreLog
    {
        private readonly ConcurrentQueue<(long Id, Guid LockId)> _claims = new();

        public IReadOnlyList<(long Id, Guid LockId)> Claims => _claims.ToArray();

        /// <summary>Runs before the real update. Throwing here is the crash.</summary>
        public Action? BeforeMarkPublished { get; set; }

        public TaskCompletionSource MarkPublishedCalled { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource MarkPublishedSucceeded { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void AddClaim(OutboxMessage message) => _claims.Enqueue((message.Id, message.LockId!.Value));
    }

    private sealed class ObservedOutboxStore(OutboxStore inner, StoreLog log) : IOutboxStore
    {
        public async Task<IReadOnlyList<OutboxMessage>> ClaimAsync(
            int maxMessages, TimeSpan lease, CancellationToken cancellationToken)
        {
            var claimed = await inner.ClaimAsync(maxMessages, lease, cancellationToken);
            foreach (var message in claimed)
            {
                log.AddClaim(message);
            }

            return claimed;
        }

        public async Task<bool> MarkPublishedAsync(long id, Guid lockId, CancellationToken cancellationToken)
        {
            try
            {
                log.BeforeMarkPublished?.Invoke();
            }
            finally
            {
                log.MarkPublishedCalled.TrySetResult();
            }

            var marked = await inner.MarkPublishedAsync(id, lockId, cancellationToken);
            if (marked)
            {
                log.MarkPublishedSucceeded.TrySetResult();
            }

            return marked;
        }

        public Task<bool> RescheduleAsync(
            long id, Guid lockId, TimeSpan delay, CancellationToken cancellationToken) =>
            inner.RescheduleAsync(id, lockId, delay, cancellationToken);
    }

    private sealed class CountedHandler(IQuoteEventHandler inner, Action onCall) : IQuoteEventHandler
    {
        public Task<string> HandleAsync(QuotePublishedEvent quoteEvent, CancellationToken cancellationToken)
        {
            onCall();
            return inner.HandleAsync(quoteEvent, cancellationToken);
        }
    }
}
