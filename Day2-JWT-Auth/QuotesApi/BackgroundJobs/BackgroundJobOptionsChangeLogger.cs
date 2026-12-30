using Microsoft.Extensions.Options;

namespace QuotesApi.BackgroundJobs;

/// <summary>Logs each successful runtime change of the background-job settings.</summary>
public sealed class BackgroundJobOptionsChangeLogger(
    IOptionsMonitor<BackgroundJobOptions> options,
    ILogger<BackgroundJobOptionsChangeLogger> logger) : IHostedService, IDisposable
{
    private int _retryAfterSeconds;
    private IDisposable? _subscription;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _retryAfterSeconds = options.CurrentValue.RetryAfterSeconds;
        _subscription = options.OnChange(LogChange);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose() => _subscription?.Dispose();

    // Also called when nothing changed: after a rejected change, and repeatedly for one file save.
    private void LogChange(BackgroundJobOptions changed)
    {
        var previous = Interlocked.Exchange(ref _retryAfterSeconds, changed.RetryAfterSeconds);
        if (previous != changed.RetryAfterSeconds)
        {
            logger.LogInformation(
                "Background-job Retry-After changed from {PreviousSeconds} to {CurrentSeconds} seconds",
                previous, changed.RetryAfterSeconds);
        }
    }
}
