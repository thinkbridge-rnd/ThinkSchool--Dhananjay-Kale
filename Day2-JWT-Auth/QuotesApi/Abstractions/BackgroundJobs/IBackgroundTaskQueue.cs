namespace QuotesApi.Abstractions.BackgroundJobs;

/// <summary>
/// Describes a queued job. It holds metadata only, never delegates or services,
/// so nothing scoped to the HTTP request can outlive that request.
/// </summary>
public sealed record BackgroundWorkItem(Guid JobId, string JobType, string CorrelationId);

/// <summary>Bounded, in-memory, first-in first-out queue of background jobs.</summary>
public interface IBackgroundTaskQueue
{
    /// <summary>Number of jobs waiting to start.</summary>
    int Count { get; }

    /// <summary>
    /// Adds a job without waiting. Returns false when the queue is full or no
    /// longer accepts work.
    /// </summary>
    bool TryEnqueue(BackgroundWorkItem workItem);

    /// <summary>Waits asynchronously for the next job.</summary>
    ValueTask<BackgroundWorkItem> DequeueAsync(CancellationToken cancellationToken);

    /// <summary>Permanently stops accepting new jobs.</summary>
    void CompleteAdding();
}
