using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace QuotesApi.BackgroundJobs;

/// <summary>
/// Keeps the options the same for one scope (one request), starting from the first read.
/// The default snapshot binds the configuration again in every scope, so it would log a
/// rejected change on every request and could read a file that failed to reload. This one
/// takes the value that IOptionsMonitor has already validated.
/// </summary>
public sealed class BackgroundJobOptionsSnapshot(
    IOptionsMonitor<BackgroundJobOptions> monitor) : IOptionsSnapshot<BackgroundJobOptions>
{
    private readonly ConcurrentDictionary<string, BackgroundJobOptions> _values = new();

    public BackgroundJobOptions Value => Get(Options.DefaultName);

    public BackgroundJobOptions Get(string? name) =>
        _values.GetOrAdd(name ?? Options.DefaultName, monitor.Get);
}
