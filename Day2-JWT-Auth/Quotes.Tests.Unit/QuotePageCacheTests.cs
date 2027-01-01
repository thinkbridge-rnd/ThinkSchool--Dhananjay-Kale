using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Caching;
using QuotesApi.Contracts;

namespace Quotes.Tests.Unit;

/// <summary>
/// The real HybridCache with its in-memory level only: no SQL Server and no Redis.
/// Loads wait on gates that the test opens, so nothing depends on sleeps.
/// </summary>
public sealed class QuotePageCacheTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly ServiceProvider _services;
    private readonly QuotePageCache _cache;

    public QuotePageCacheTests()
    {
        var services = new ServiceCollection();
        services.AddHybridCache();
        _services = services.BuildServiceProvider();
        _cache = new QuotePageCache(_services.GetRequiredService<HybridCache>(), enabled: true);
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task GetPage_SecondRead_IsServedFromTheCache()
    {
        var loads = 0;
        Task<QuotePageResponse> Load(CancellationToken _) => Task.FromResult(Page(1, 20, $"load {++loads}"));

        var first = await _cache.GetPageAsync(1, 20, Load, CancellationToken.None);
        var second = await _cache.GetPageAsync(1, 20, Load, CancellationToken.None);

        loads.Should().Be(1);
        first.Items.Single().Text.Should().Be("load 1");
        second.Should().BeEquivalentTo(first);
    }

    [Fact]
    public async Task GetPage_AfterTheLastCachedPage_LoadsEveryTime()
    {
        const int page = QuotePageCache.MaxCachedPage + 1;
        var loads = 0;
        Task<QuotePageResponse> Load(CancellationToken _) => Task.FromResult(Page(page, 20, $"load {++loads}"));

        await _cache.GetPageAsync(page, 20, Load, CancellationToken.None);
        var second = await _cache.GetPageAsync(page, 20, Load, CancellationToken.None);

        loads.Should().Be(2);
        second.Items.Single().Text.Should().Be("load 2");
    }

    [Fact]
    public async Task GetPage_FiftyOverlappingCallers_ShareOneLoad()
    {
        const int callers = 50;
        var load = new GatedLoad(Page(1, 20, "shared"));

        // Each call returns only after it has started or joined the load.
        var calls = Enumerable.Range(0, callers)
            .Select(_ => _cache.GetPageAsync(1, 20, load.RunAsync, CancellationToken.None))
            .ToArray();

        calls.Should().OnlyContain(call => !call.IsCompleted, "every caller must be waiting before the load ends");
        load.Release();
        var responses = await Task.WhenAll(calls).WaitAsync(Timeout);

        load.Runs.Should().Be(1);
        responses.Should().HaveCount(callers)
            .And.OnlyContain(response => response.Items.Single().Text == "shared");
    }

    [Fact]
    public async Task GetPage_DifferentPagesAndSizes_HaveSeparateEntries()
    {
        (int Page, int Size)[] requests = [(1, 20), (2, 20), (1, 10), (2, 10)];
        var loads = new ConcurrentQueue<(int, int)>();

        for (var round = 0; round < 2; round++)
        {
            foreach (var (page, size) in requests)
            {
                var response = await _cache.GetPageAsync(page, size, _ =>
                {
                    loads.Enqueue((page, size));
                    return Task.FromResult(Page(page, size, $"{page}/{size}"));
                }, CancellationToken.None);

                response.Page.Should().Be(page);
                response.Size.Should().Be(size);
                response.Items.Single().Text.Should().Be($"{page}/{size}");
            }
        }

        loads.Should().Equal(requests);
    }

    [Fact]
    public async Task Invalidate_DuringALoad_OldDataIsNotServedToLaterCallers()
    {
        var oldLoad = new GatedLoad(Page(1, 20, "old"));
        var newLoads = 0;
        Task<QuotePageResponse> LoadNew(CancellationToken _)
        {
            newLoads++;
            return Task.FromResult(Page(1, 20, "new"));
        }

        var callerBeforeWrite = _cache.GetPageAsync(1, 20, oldLoad.RunAsync, CancellationToken.None);
        _cache.Invalidate();

        // The old load is still running: this caller must not join it.
        var duringOldLoad = await _cache.GetPageAsync(1, 20, LoadNew, CancellationToken.None).WaitAsync(Timeout);
        callerBeforeWrite.IsCompleted.Should().BeFalse();
        duringOldLoad.Items.Single().Text.Should().Be("new");

        oldLoad.Release();
        (await callerBeforeWrite.WaitAsync(Timeout)).Items.Single().Text.Should().Be("old");

        var afterOldLoad = await _cache.GetPageAsync(1, 20, LoadNew, CancellationToken.None);
        afterOldLoad.Items.Single().Text.Should().Be("new");
        newLoads.Should().Be(1);
        oldLoad.Runs.Should().Be(1);
    }

    [Fact]
    public async Task GetPage_FirstCallerCancels_SharedLoadStillFinishesForEveryone()
    {
        using var firstCaller = new CancellationTokenSource();
        var load = new GatedLoad(Page(1, 20, "shared"));

        var first = _cache.GetPageAsync(1, 20, load.RunAsync, firstCaller.Token);
        var second = _cache.GetPageAsync(1, 20, load.RunAsync, CancellationToken.None);
        await firstCaller.CancelAsync();

        load.Token.IsCancellationRequested.Should().BeFalse("other callers depend on this load");
        first.IsCompleted.Should().BeFalse("the first caller waits, so its DbContext stays alive for the load");
        second.IsCompleted.Should().BeFalse();

        load.Release();
        (await second.WaitAsync(Timeout)).Items.Single().Text.Should().Be("shared");
        (await first.WaitAsync(Timeout)).Items.Single().Text.Should().Be("shared");
        load.Runs.Should().Be(1);
    }

    private static QuotePageResponse Page(int page, int size, string text) =>
        new([new QuoteResponse(1, "Author", text)], page, size, 1);

    /// <summary>A load that counts its runs and does not finish until it is released.</summary>
    private sealed class GatedLoad(QuotePageResponse response)
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        public CancellationToken Token { get; private set; }

        public async Task<QuotePageResponse> RunAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _runs);
            Token = cancellationToken;
            await _gate.Task.WaitAsync(cancellationToken);
            return response;
        }

        public void Release() => _gate.TrySetResult();
    }
}
