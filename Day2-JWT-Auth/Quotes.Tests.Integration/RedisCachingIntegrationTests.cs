using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection;
using Quotes.Tests.Integration.Support;
using QuotesApi.Contracts;
using QuotesApi.Diagnostics;
using Testcontainers.Redis;

namespace Quotes.Tests.Integration;

/// <summary>
/// The quote page cache with Redis as its second level. A test that needs Redis starts its
/// own container, so stopping it cannot affect another test. The class is in the SQL Server
/// collection because xUnit runs separate collections in parallel.
/// </summary>
[Collection("SQL Server collection")]
public sealed class RedisCachingIntegrationTests(MsSqlContainerFixture fixture) : IAsyncLifetime
{
    private const string RedisImage = "redis:7.4-alpine";
    private const long RedisMemoryLimit = 64 * 1024 * 1024;
    private const string KeyPrefix = "QuotesApi:";
    private const string FirstPage = "/api/quotes?page=1&size=20";
    private const int CommandsPerLoad = 2;

    // Nothing listens here.
    private const string UnreachableRedis = "127.0.0.1:1";

    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan RedisWriteTimeout = TimeSpan.FromSeconds(10);

    // Pages stay in memory for 30 seconds.
    private static readonly TimeSpan MemoryExpiryTimeout = TimeSpan.FromSeconds(45);

    // Every request must finish within this time, also while Redis is down.
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private SqlServerTestDatabase? _database;
    private IntegrationWebApplicationFactory? _factory;

    public async Task InitializeAsync()
    {
        _database = await SqlServerTestDatabase.CreateAsync(fixture);
        _factory = new IntegrationWebApplicationFactory(_database.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        try
        {
            _factory?.Dispose();
        }
        finally
        {
            if (_database is not null)
            {
                await _database.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task GetQuotes_AfterMemoryExpiry_IsServedFromRedisWithoutSql()
    {
        await using var redis = CreateRedis();
        await StartAsync(redis);
        await using var app = CreateApp(redis.GetConnectionString());
        using var client = await SignInAsync(app);
        await client.CreateQuoteAsync();
        var memory = app.Services.GetRequiredService<IMemoryCache>();
        var counter = app.Services.GetRequiredService<SqlCommandCounter>();

        var before = counter.Count;
        var loaded = await client.GetFromJsonAsync<QuotePageResponse>(FirstPage);
        Assert.Equal(CommandsPerLoad, counter.Count - before);

        // The write to Redis can finish after the response.
        var redisKey = await WaitForFirstPageKeyAsync(redis);
        var memoryKey = redisKey[KeyPrefix.Length..];
        Assert.True(memory.TryGetValue(memoryKey, out _), "The page should be in memory first.");

        await WaitUntilAsync(
            () => Task.FromResult(!memory.TryGetValue(memoryKey, out _)),
            MemoryExpiryTimeout,
            "The page did not expire from memory.");
        Assert.Equal(redisKey, await FindFirstPageKeyAsync(redis)); // Redis still has it

        before = counter.Count;
        var fromRedis = await client.GetFromJsonAsync<QuotePageResponse>(FirstPage);

        Assert.Equal(0, counter.Count - before);
        Assert.Equal(loaded!.Items, fromRedis!.Items);
        Assert.Equal(loaded.TotalCount, fromRedis.TotalCount);
        Assert.True(memory.TryGetValue(memoryKey, out _), "The page should be back in memory.");
    }

    [Fact]
    public async Task Api_RedisUnavailableAtStartup_ReadsAndWritesWork()
    {
        await using var app = CreateApp(UnreachableRedis);
        using var client = await SignInAsync(app);

        await AssertReadsAndWritesWorkAsync(client);

        await AssertRedisFailsAsync(app);
    }

    [Fact]
    public async Task Api_RedisStopsWhileRunning_ReadsAndWritesWork()
    {
        await using var redis = CreateRedis();
        await StartAsync(redis);
        await using var app = CreateApp(redis.GetConnectionString());
        using var client = await SignInAsync(app);
        await client.CreateQuoteAsync();
        await client.GetFromJsonAsync<QuotePageResponse>(FirstPage);
        await WaitForFirstPageKeyAsync(redis); // Redis was in use before it stopped

        using (var timeout = new CancellationTokenSource(StartTimeout))
        {
            await redis.StopAsync(timeout.Token);
        }

        await AssertReadsAndWritesWorkAsync(client);

        await AssertRedisFailsAsync(app);
    }

    /// <summary>
    /// Reads a page that was never cached, then creates, updates and deletes a quote and
    /// checks that the next read shows each change.
    /// </summary>
    private static async Task AssertReadsAndWritesWorkAsync(HttpClient client)
    {
        var uncached = await client.GetAsync("/api/quotes?page=1&size=7");
        Assert.Equal(HttpStatusCode.OK, uncached.StatusCode);
        var original = await ReadFirstPageAsync(client);

        var created = await client.CreateQuoteAsync(author: "Old Author");
        var afterPost = await ReadFirstPageAsync(client);
        Assert.Contains(created, afterPost.Items);
        Assert.Equal(original.TotalCount + 1, afterPost.TotalCount);

        var put = await client.PutAsJsonAsync($"/api/quotes/{created.Id}", new { author = "New Author" });
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        var afterPut = await ReadFirstPageAsync(client);
        Assert.Contains(created with { Author = "New Author" }, afterPut.Items);

        var delete = await client.DeleteAsync($"/api/quotes/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        var afterDelete = await ReadFirstPageAsync(client);
        Assert.Equal(original.Items, afterDelete.Items);
        Assert.Equal(original.TotalCount, afterDelete.TotalCount);
    }

    private static async Task<QuotePageResponse> ReadFirstPageAsync(HttpClient client)
    {
        var response = await client.GetAsync(FirstPage);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<QuotePageResponse>())!;
    }

    /// <summary>Proves that the application really had a Redis cache that could not be used.</summary>
    private static async Task AssertRedisFailsAsync(WebApplicationFactory<global::Program> app)
    {
        var redis = Assert.IsAssignableFrom<RedisCache>(app.Services.GetRequiredService<IDistributedCache>());
        await Assert.ThrowsAnyAsync<Exception>(() => redis.GetAsync("outage-check"));
    }

    private WebApplicationFactory<global::Program> CreateApp(string redisConnectionString) =>
        _factory!.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:Redis", redisConnectionString));

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<global::Program> app)
    {
        var client = app.CreateClient();
        client.Timeout = RequestTimeout;
        return client.UseBearer((await client.LoginAsync()).AccessToken);
    }

    private static RedisContainer CreateRedis() =>
        new RedisBuilder(RedisImage)
            .WithCreateParameterModifier(parameters => parameters.HostConfig!.Memory = RedisMemoryLimit)
            .Build();

    private static async Task StartAsync(RedisContainer redis)
    {
        using var timeout = new CancellationTokenSource(StartTimeout);
        await redis.StartAsync(timeout.Token);
    }

    private static async Task<string> WaitForFirstPageKeyAsync(RedisContainer redis)
    {
        string? key = null;
        await WaitUntilAsync(
            async () => (key = await FindFirstPageKeyAsync(redis)) is not null,
            RedisWriteTimeout,
            "The page was not written to Redis.");
        return key!;
    }

    private static async Task<string?> FindFirstPageKeyAsync(RedisContainer redis)
    {
        var result = await redis.ExecAsync(["redis-cli", "--scan", "--pattern", $"{KeyPrefix}quotes:page:*:1:20"]);
        Assert.Equal(0, result.ExitCode);
        return result.Stdout
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SingleOrDefault();
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout, string failure)
    {
        var elapsed = Stopwatch.StartNew();
        while (!await condition())
        {
            Assert.True(elapsed.Elapsed < timeout, failure);
            await Task.Delay(TimeSpan.FromMilliseconds(100));
        }
    }
}
