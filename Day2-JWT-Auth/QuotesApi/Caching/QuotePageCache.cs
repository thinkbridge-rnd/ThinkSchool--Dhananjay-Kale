using Microsoft.Extensions.Caching.Hybrid;
using QuotesApi.Contracts;

namespace QuotesApi.Caching;

/// <summary>
/// Caches pages of quotes in memory (L1) and, when configured, Redis (L2). Concurrent
/// requests for the same uncached page share one load. Register as a singleton.
/// </summary>
/// <remarks>
/// Every key contains this instance's ID and a generation number, so entries are never
/// shared with another process, including an earlier run of this one. Other running
/// instances do not see <see cref="Invalidate"/> and can serve old pages for up to
/// <see cref="Expiration"/>.
/// </remarks>
public sealed class QuotePageCache(HybridCache cache, bool enabled)
{
    public static readonly TimeSpan Expiration = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan LocalExpiration = TimeSpan.FromSeconds(30);

    /// <summary>Later pages are not cached, so anonymous callers cannot fill the memory.</summary>
    public const int MaxCachedPage = 10;

    private static readonly HybridCacheEntryOptions EntryOptions = new()
    {
        Expiration = Expiration,
        LocalCacheExpiration = LocalExpiration
    };

    private readonly string _instanceId = Guid.NewGuid().ToString("N");
    private long _generation;

    /// <summary>Returns the cached page, or loads it. Page and size must already be valid.</summary>
    /// <param name="load">
    /// May use the request's scoped services: the request that starts a load waits for it to finish.
    /// </param>
    /// <param name="cancellationToken">
    /// Used only when the cache is bypassed: when it is disabled, or after <see cref="MaxCachedPage"/>.
    /// </param>
    public async Task<QuotePageResponse> GetPageAsync(
        int page,
        int size,
        Func<CancellationToken, Task<QuotePageResponse>> load,
        CancellationToken cancellationToken)
    {
        if (!enabled || page > MaxCachedPage)
        {
            return await load(cancellationToken);
        }

        // CancellationToken.None is deliberate. Other requests may be waiting for this load,
        // so one disconnected client must not end it or dispose the DbContext it uses. With a
        // cancellable token, HybridCache also runs the load without the request's trace and
        // log context.
        return await cache.GetOrCreateAsync(
            CreateKey(page, size),
            async token => await load(token),
            EntryOptions,
            cancellationToken: CancellationToken.None);
    }

    /// <summary>
    /// Makes this instance stop using every page cached so far. Call it after a write commits.
    /// A load that is still running stores its result under the old generation, where no later
    /// request looks. Old entries are not deleted; they expire.
    /// </summary>
    public void Invalidate() => Interlocked.Increment(ref _generation);

    // Change "v1" when the shape of QuotePageResponse changes.
    private string CreateKey(int page, int size) =>
        $"quotes:page:v1:{_instanceId}:{Interlocked.Read(ref _generation)}:{page}:{size}";
}
