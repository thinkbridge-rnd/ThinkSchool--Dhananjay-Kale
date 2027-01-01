using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Quotes.Tests.Integration.Support;
using QuotesApi.Contracts;
using QuotesApi.Diagnostics;

namespace Quotes.Tests.Integration;

/// <summary>
/// The quote page cache behind the real API and SQL Server. Redis is blank, so pages
/// are cached in memory only. Every test has its own factory and database.
/// </summary>
[Collection("SQL Server collection")]
public sealed class QuoteCachingIntegrationTests(MsSqlContainerFixture fixture) : IAsyncLifetime
{
    private const string FirstPage = "/api/quotes?page=1&size=20";

    // One page load runs a COUNT and a page query.
    private const int CommandsPerLoad = 2;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private SqlServerTestDatabase? _database;
    private IntegrationWebApplicationFactory? _factory;

    public async Task InitializeAsync()
    {
        _database = await SqlServerTestDatabase.CreateAsync(fixture);
        _factory = new IntegrationWebApplicationFactory(_database.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        _factory?.Dispose();

        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    [Fact]
    public async Task GetQuotes_CacheHit_RunsNoSqlCommands()
    {
        using var client = await SignInAsync(_factory!);
        await client.CreateQuoteAsync();

        var (miss, missCommands) = await GetPageAndCountCommandsAsync(_factory!, client);
        var (hit, hitCommands) = await GetPageAndCountCommandsAsync(_factory!, client);
        var (_, otherSizeCommands) = await GetPageAndCountCommandsAsync(
            _factory!, client, "/api/quotes?page=1&size=5");

        Assert.Equal(CommandsPerLoad, missCommands);
        Assert.Equal(0, hitCommands);
        Assert.Equal(CommandsPerLoad, otherSizeCommands);
        Assert.Single(miss.Items);
        Assert.Equal(miss.Items, hit.Items);
        Assert.Equal(miss.TotalCount, hit.TotalCount);
    }

    [Fact]
    public async Task GetQuotes_TwentyConcurrentRequests_RunOneLoad()
    {
        const int requests = 20;
        using var gate = new PageLoadGate(holdAfterReading: false);
        await using var app = CreateApp(services => services.AddPageLoadGate(gate).AddWaiterCounting(requests));
        using var client = await SignInAsync(app);
        var quote = await client.CreateQuoteAsync();
        var waiters = Assert.IsType<WaiterCountingHybridCache>(app.Services.GetRequiredService<HybridCache>());
        var counter = app.Services.GetRequiredService<SqlCommandCounter>();
        var before = counter.Count;

        var pending = Enumerable.Range(0, requests).Select(_ => client.GetAsync(FirstPage)).ToArray();
        await waiters.AllWaiting.WaitAsync(Timeout);

        // All requests are inside HybridCache and the only load has not reached SQL Server.
        Assert.Equal(1, gate.Loads);
        Assert.Equal(before, counter.Count);
        Assert.All(pending, request => Assert.False(request.IsCompleted));

        gate.Release();
        var responses = await Task.WhenAll(pending).WaitAsync(Timeout);

        Assert.Equal(requests, responses.Length);
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var page = await response.Content.ReadFromJsonAsync<QuotePageResponse>();
            Assert.Equal(quote, Assert.Single(page!.Items));
        }

        Assert.Equal(requests, waiters.Waiters);
        Assert.Equal(1, gate.Loads);
        Assert.Equal(CommandsPerLoad, counter.Count - before);
    }

    [Fact]
    public async Task PostQuote_NextRead_IncludesTheNewQuote()
    {
        using var client = await SignInAsync(_factory!);
        await client.CreateQuoteAsync();
        await FillCacheAsync(client);

        var created = await client.CreateQuoteAsync(author: "New Author");

        var (page, commands) = await GetPageAndCountCommandsAsync(_factory!, client);
        Assert.Equal(CommandsPerLoad, commands);
        Assert.Equal(2, page.TotalCount);
        Assert.Contains(created, page.Items);
    }

    [Fact]
    public async Task PutQuote_NextRead_HasTheNewAuthor()
    {
        using var client = await SignInAsync(_factory!);
        var quote = await client.CreateQuoteAsync(author: "Old Author");
        await FillCacheAsync(client);

        var response = await client.PutAsJsonAsync($"/api/quotes/{quote.Id}", new { author = "New Author" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var (page, commands) = await GetPageAndCountCommandsAsync(_factory!, client);
        Assert.Equal(CommandsPerLoad, commands);
        Assert.Equal(quote with { Author = "New Author" }, Assert.Single(page.Items));
    }

    [Fact]
    public async Task DeleteQuote_NextRead_DoesNotIncludeIt()
    {
        using var client = await SignInAsync(_factory!);
        var deleted = await client.CreateQuoteAsync();
        var kept = await client.CreateQuoteAsync();
        await FillCacheAsync(client);

        var response = await client.DeleteAsync($"/api/quotes/{deleted.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var (page, commands) = await GetPageAndCountCommandsAsync(_factory!, client);
        Assert.Equal(CommandsPerLoad, commands);
        Assert.Equal(1, page.TotalCount);
        Assert.Equal(kept, Assert.Single(page.Items));
    }

    [Fact]
    public async Task FailedWrites_KeepTheCachedPage()
    {
        using var client = await SignInAsync(_factory!);
        await client.CreateQuoteAsync();
        await FillCacheAsync(client);

        var invalid = await client.PostAsJsonAsync("/api/quotes", new { author = "", text = "" });
        var missingPut = await client.PutAsJsonAsync("/api/quotes/999999", new { author = "Nobody" });
        var missingDelete = await client.DeleteAsync("/api/quotes/999999");

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missingPut.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missingDelete.StatusCode);
        var (_, commands) = await GetPageAndCountCommandsAsync(_factory!, client);
        Assert.Equal(0, commands);
    }

    [Fact]
    public async Task PostQuote_DuringARunningLoad_OldPageIsNotServedToLaterRequests()
    {
        using var gate = new PageLoadGate(holdAfterReading: true);
        await using var app = CreateApp(services => services.AddPageLoadGate(gate));
        using var client = await SignInAsync(app);
        await client.CreateQuoteAsync();

        // This request has read the old rows, but its load has not finished.
        var startedBeforeWrite = client.GetFromJsonAsync<QuotePageResponse>(FirstPage);
        await gate.Held.WaitAsync(Timeout);
        var created = await client.CreateQuoteAsync(author: "Written during the load");

        var duringLoad = await client.GetFromJsonAsync<QuotePageResponse>(FirstPage).WaitAsync(Timeout);
        Assert.False(startedBeforeWrite.IsCompleted);
        Assert.Contains(created, duringLoad!.Items);
        Assert.Equal(2, duringLoad.TotalCount);

        gate.Release();
        var old = await startedBeforeWrite.WaitAsync(Timeout);
        Assert.Equal(1, old!.TotalCount); // its read began before the write

        var (afterLoad, commands) = await GetPageAndCountCommandsAsync(app, client);
        Assert.Contains(created, afterLoad.Items);
        Assert.Equal(0, commands);
        Assert.Equal(2, gate.Loads);
    }

    private WebApplicationFactory<global::Program> CreateApp(Action<IServiceCollection> configure) =>
        _factory!.WithWebHostBuilder(builder => builder.ConfigureTestServices(configure));

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<global::Program> app)
    {
        var client = app.CreateClient();
        return client.UseBearer((await client.LoginAsync()).AccessToken);
    }

    /// <summary>Loads the first page and proves that it is cached.</summary>
    private async Task FillCacheAsync(HttpClient client)
    {
        await GetPageAndCountCommandsAsync(_factory!, client);
        var (_, commands) = await GetPageAndCountCommandsAsync(_factory!, client);
        Assert.Equal(0, commands);
    }

    private static async Task<(QuotePageResponse Page, long Commands)> GetPageAndCountCommandsAsync(
        WebApplicationFactory<global::Program> app, HttpClient client, string url = FirstPage)
    {
        var counter = app.Services.GetRequiredService<SqlCommandCounter>();
        var before = counter.Count;
        var page = await client.GetFromJsonAsync<QuotePageResponse>(url);
        return (page!, counter.Count - before);
    }
}
