using System.Threading.Channels;
using QuotesApi.Abstractions.BackgroundJobs;

namespace QuotesApi.BackgroundJobs;

public sealed class BackgroundTaskQueue : IBackgroundTaskQueue
{
    public const int DefaultCapacity = 100;

    private readonly Channel<BackgroundWorkItem> _channel;

    // Guards _addingCompleted together with the channel write, so no job can be
    // accepted once CompleteAdding has returned.
    private readonly Lock _addingLock = new();
    private bool _addingCompleted;

    public BackgroundTaskQueue(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);

        // With Wait, TryWrite returns false when the channel is full. The Drop*
        // modes would return true and silently lose a job.
        _channel = Channel.CreateBounded<BackgroundWorkItem>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true
            });
    }

    public int Count => _channel.Reader.Count;

    public bool TryEnqueue(BackgroundWorkItem workItem)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        ArgumentException.ThrowIfNullOrWhiteSpace(workItem.JobType);
        ArgumentException.ThrowIfNullOrWhiteSpace(workItem.CorrelationId);

        if (workItem.JobId == Guid.Empty)
        {
            throw new ArgumentException("Job ID must not be empty.", nameof(workItem));
        }

        // TryWrite never waits for space, so the lock is held only briefly.
        lock (_addingLock)
        {
            return !_addingCompleted && _channel.Writer.TryWrite(workItem);
        }
    }

    public ValueTask<BackgroundWorkItem> DequeueAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAsync(cancellationToken);

    // The channel itself stays open: completing it would make a waiting
    // DequeueAsync throw ChannelClosedException instead of waiting for cancellation.
    public void CompleteAdding()
    {
        lock (_addingLock)
        {
            _addingCompleted = true;
        }
    }
}
