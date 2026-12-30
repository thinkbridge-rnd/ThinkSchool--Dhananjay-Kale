using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Quotes.Tests.Integration.Support;
using QuotesApi.Data;
using QuotesApi.Messaging;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace Quotes.Tests.Integration;

/// <summary>
/// Creating a quote saves the quote and its outbox message together or not at all, on
/// real SQL Server. Every check reads through a new DbContext, so it sees only what was
/// committed.
/// </summary>
[Collection("SQL Server collection")]
public sealed class OutboxQuoteCreationTests(MsSqlContainerFixture fixture)
{
    [Fact]
    public async Task CreateQuote_StoresOnePendingMessageWithTheEventAndTheRequestCorrelationId()
    {
        const string traceIdentifier = "outbox-test-request-1";
        await using var database = await SqlServerTestDatabase.CreateAsync(fixture);
        await using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IStartupFilter>(new FixedTraceIdentifier(traceIdentifier))));
        using var client = await SignInAsync(app);

        var created = await client.CreateQuoteAsync();

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(created.Id, (await db.Quotes.AsNoTracking().SingleAsync()).Id);

        var message = await db.OutboxMessages.AsNoTracking().SingleAsync();
        Assert.Equal(created.Id, QuotePublishedEvent.Parse(message.Payload).QuoteId);
        Assert.Equal(QuotePublishedEvent.ForQuote(created.Id).Serialize(), message.Payload);
        Assert.Equal("QuotePublished", message.EventType);
        Assert.Equal(traceIdentifier, message.CorrelationId);
        Assert.NotEqual(Guid.Empty, message.MessageId);
        Assert.Equal(factory.Clock.UtcNow.UtcDateTime, message.OccurredAt);
        Assert.Equal(message.OccurredAt, message.NextAttemptAt);
        Assert.Equal(0, message.AttemptCount);
        Assert.Null(message.PublishedAt);
    }

    [Fact]
    public async Task CreateQuote_Twice_StoresOneMessageForEachQuote()
    {
        await using var database = await SecurityTestDatabase.CreateAsync(fixture);

        var first = await CreateAsync(database);
        var second = await CreateAsync(database);

        await using var context = database.NewContext();
        var messages = await context.OutboxMessages.AsNoTracking().OrderBy(message => message.Id).ToListAsync();
        Assert.Equal(
            [first.Id, second.Id],
            messages.Select(message => QuotePublishedEvent.Parse(message.Payload).QuoteId));
        Assert.Equal(2, messages.Select(message => message.MessageId).Distinct().Count());
    }

    [Fact]
    public async Task CreateQuote_WhenSqlServerRejectsTheOutboxRow_Returns500AndRollsBackTheQuote()
    {
        await using var database = await SqlServerTestDatabase.CreateAsync(fixture);
        await using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        using var client = await SignInAsync(factory);
        await factory.WithDbContextAsync(db => db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE [OutboxMessages] ADD CONSTRAINT [CK_Test_RejectAll] CHECK (1 = 0)"));

        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Author", text = "Rolled back" });

        await response.AssertProblemAsync(HttpStatusCode.InternalServerError);
        Assert.Equal((0, 0), await factory.WithDbContextAsync(CountRowsAsync));

        await factory.WithDbContextAsync(db => db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE [OutboxMessages] DROP CONSTRAINT [CK_Test_RejectAll]"));
        var created = await client.CreateQuoteAsync();

        // A rollback does not give identity values back. ID 2 therefore proves that the
        // failed request had really inserted its quote before it was rolled back.
        Assert.Equal(2, created.Id);
        Assert.Equal((1, 1), await factory.WithDbContextAsync(CountRowsAsync));
    }

    [Fact]
    public async Task CreateQuote_WhenTheOutboxMessageIsInvalid_RollsBackTheQuote()
    {
        await using var database = await SecurityTestDatabase.CreateAsync(fixture);

        await Assert.ThrowsAsync<ArgumentException>(() => CreateAsync(database, correlationId: " "));

        await using var context = database.NewContext();
        Assert.Equal((0, 0), await CountRowsAsync(context));
    }

    [Fact]
    public async Task CreateQuote_WhenTheCommitFails_StoresNeitherRow()
    {
        var interceptor = new FailingCommitInterceptor();
        await using var database = await SecurityTestDatabase.CreateAsync(fixture, interceptor);
        interceptor.Enabled = true; // the migrations have been committed

        await Assert.ThrowsAsync<TimeoutException>(() => CreateAsync(database));

        await using var context = database.NewContext();
        Assert.Equal((0, 0), await CountRowsAsync(context));
    }

    private static async Task<Quote> CreateAsync(SecurityTestDatabase database, string correlationId = "correlation-1")
    {
        await using var context = database.NewContext();
        return await new QuoteRepository(context, new FakeClock(), NullLogger<QuoteRepository>.Instance)
            .CreateAsync(Quote.Create("Author", "Text").Value, correlationId, CancellationToken.None);
    }

    private static async Task<(int Quotes, int Messages)> CountRowsAsync(ApplicationDbContext context) =>
        (await context.Quotes.IgnoreQueryFilters().CountAsync(), await context.OutboxMessages.CountAsync());

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<global::Program> app)
    {
        var client = app.CreateClient();
        return client.UseBearer((await client.LoginAsync()).AccessToken);
    }

    /// <summary>Gives every request a known HttpContext.TraceIdentifier.</summary>
    private sealed class FixedTraceIdentifier(string value) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.TraceIdentifier = value;
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private sealed class FailingCommitInterceptor : DbTransactionInterceptor
    {
        public volatile bool Enabled;

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default) =>
            Enabled ? throw new TimeoutException("commit failed") : ValueTask.FromResult(result);
    }
}
