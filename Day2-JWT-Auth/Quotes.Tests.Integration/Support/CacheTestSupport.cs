using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace Quotes.Tests.Integration.Support;

/// <summary>
/// Passes every call to the real HybridCache and counts the callers that are waiting for a load.
/// HybridCache starts or joins a load before GetOrCreateAsync returns, so an unfinished
/// result means that the caller is already part of that load.
/// </summary>
public sealed class WaiterCountingHybridCache(HybridCache inner, int expectedWaiters) : HybridCache
{
    private readonly TaskCompletionSource _allWaiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _waiters;

    public int Waiters => Volatile.Read(ref _waiters);

    /// <summary>Completes when the expected number of callers are waiting.</summary>
    public Task AllWaiting => _allWaiting.Task;

    public override ValueTask<T> GetOrCreateAsync<TState, T>(
        string key,
        TState state,
        Func<TState, CancellationToken, ValueTask<T>> factory,
        HybridCacheEntryOptions? options = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        var result = inner.GetOrCreateAsync(key, state, factory, options, tags, cancellationToken);
        if (!result.IsCompleted && Interlocked.Increment(ref _waiters) == expectedWaiters)
        {
            _allWaiting.TrySetResult();
        }

        return result;
    }

    public override ValueTask SetAsync<T>(
        string key,
        T value,
        HybridCacheEntryOptions? options = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default) =>
        inner.SetAsync(key, value, options, tags, cancellationToken);

    public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) =>
        inner.RemoveAsync(key, cancellationToken);

    public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default) =>
        inner.RemoveByTagAsync(tag, cancellationToken);
}

/// <summary>Counts page loads and holds the first one until it is released. Disposing releases it.</summary>
public sealed class PageLoadGate(bool holdAfterReading) : IDisposable
{
    // Only stops a broken test from hanging.
    private static readonly TimeSpan MaximumHold = TimeSpan.FromSeconds(60);

    private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _loads;

    public int Loads => Volatile.Read(ref _loads);

    /// <summary>Completes when the first load has reached the gate.</summary>
    public Task Held => _held.Task;

    public void Release() => _released.TrySetResult();

    public void Dispose() => Release();

    internal async Task<T> RunAsync<T>(Func<Task<T>> read)
    {
        if (Interlocked.Increment(ref _loads) > 1)
        {
            return await read();
        }

        if (!holdAfterReading)
        {
            await HoldAsync();
            return await read();
        }

        var result = await read();
        await HoldAsync();
        return result;
    }

    private Task HoldAsync()
    {
        _held.TrySetResult();
        return _released.Task.WaitAsync(MaximumHold);
    }
}

public static class CacheTestServices
{
    /// <summary>Puts the gate around page reads. Every other repository call is unchanged.</summary>
    public static IServiceCollection AddPageLoadGate(this IServiceCollection services, PageLoadGate gate) =>
        services.Decorate<IQuoteRepository>(inner => new GatedQuoteRepository(inner, gate));

    public static IServiceCollection AddWaiterCounting(this IServiceCollection services, int expectedWaiters) =>
        services.Decorate<HybridCache>(inner => new WaiterCountingHybridCache(inner, expectedWaiters));

    private static IServiceCollection Decorate<TService>(
        this IServiceCollection services, Func<TService, TService> decorate)
        where TService : class
    {
        var original = services.Last(service => service.ServiceType == typeof(TService));
        services.Remove(original);
        services.Add(new ServiceDescriptor(
            typeof(TService),
            provider => decorate((TService)(original.ImplementationFactory?.Invoke(provider)
                ?? ActivatorUtilities.CreateInstance(provider, original.ImplementationType!))),
            original.Lifetime));
        return services;
    }

    private sealed class GatedQuoteRepository(IQuoteRepository inner, PageLoadGate gate) : IQuoteRepository
    {
        public Task<(IReadOnlyList<Quote> Items, int TotalCount)> GetPageAsync(
            int page, int size, CancellationToken cancellationToken) =>
            gate.RunAsync(() => inner.GetPageAsync(page, size, cancellationToken));

        public Task<Quote?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
            inner.GetByIdAsync(id, cancellationToken);

        public Task<Quote> CreateAsync(Quote quote, string correlationId, CancellationToken cancellationToken) =>
            inner.CreateAsync(quote, correlationId, cancellationToken);

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
            inner.DeleteAsync(id, cancellationToken);

        public Task<Result<Quote>?> UpdateAuthorAsync(int id, string author, CancellationToken cancellationToken) =>
            inner.UpdateAuthorAsync(id, author, cancellationToken);
    }
}
