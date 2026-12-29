using FluentAssertions;
using QuotesApi.Abstractions.BackgroundJobs;
using QuotesApi.BackgroundJobs;

namespace Quotes.Tests.Unit;

public class BackgroundTaskQueueTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static BackgroundWorkItem CreateItem() => new(Guid.NewGuid(), "test-job", "correlation-1");

    [Fact]
    public async Task DequeueAsync_SeveralItems_ReturnsThemInFifoOrder()
    {
        // Arrange
        var queue = new BackgroundTaskQueue();
        BackgroundWorkItem[] items = [CreateItem(), CreateItem(), CreateItem()];
        foreach (var item in items)
        {
            queue.TryEnqueue(item);
        }

        // Act
        var dequeued = new List<BackgroundWorkItem>();
        for (var i = 0; i < items.Length; i++)
        {
            dequeued.Add(await queue.DequeueAsync(CancellationToken.None).AsTask().WaitAsync(Timeout));
        }

        // Assert
        dequeued.Should().Equal(items);
    }

    [Fact]
    public void TryEnqueue_WithSpace_ReturnsTrueAndCountsItem()
    {
        var queue = new BackgroundTaskQueue();

        queue.TryEnqueue(CreateItem()).Should().BeTrue();

        queue.Count.Should().Be(1);
    }

    [Fact]
    public void TryEnqueue_DefaultCapacity_Accepts100ItemsThenReturnsFalse()
    {
        var queue = new BackgroundTaskQueue();

        for (var i = 0; i < 100; i++)
        {
            queue.TryEnqueue(CreateItem()).Should().BeTrue();
        }

        queue.TryEnqueue(CreateItem()).Should().BeFalse();
        queue.Count.Should().Be(100);
    }

    [Fact]
    public async Task TryEnqueue_FullQueue_KeepsQueuedItemAndAcceptsAgainAfterDequeue()
    {
        var queue = new BackgroundTaskQueue(capacity: 1);
        var queued = CreateItem();
        queue.TryEnqueue(queued);

        queue.TryEnqueue(CreateItem()).Should().BeFalse();

        (await queue.DequeueAsync(CancellationToken.None).AsTask().WaitAsync(Timeout)).Should().Be(queued);
        queue.TryEnqueue(CreateItem()).Should().BeTrue();
    }

    [Fact]
    public async Task DequeueAsync_EmptyQueue_WaitsUntilItemArrives()
    {
        var queue = new BackgroundTaskQueue();
        var pending = queue.DequeueAsync(CancellationToken.None).AsTask();
        pending.IsCompleted.Should().BeFalse();

        var item = CreateItem();
        queue.TryEnqueue(item);

        (await pending.WaitAsync(Timeout)).Should().Be(item);
    }

    [Fact]
    public async Task DequeueAsync_CancelledWhileWaiting_ThrowsAndKeepsQueueUsable()
    {
        var queue = new BackgroundTaskQueue();
        using var cancellation = new CancellationTokenSource();
        var pending = queue.DequeueAsync(cancellation.Token).AsTask();

        cancellation.Cancel();

        var act = () => pending.WaitAsync(Timeout);
        await act.Should().ThrowAsync<OperationCanceledException>();

        var item = CreateItem();
        queue.TryEnqueue(item).Should().BeTrue();
        (await queue.DequeueAsync(CancellationToken.None).AsTask().WaitAsync(Timeout)).Should().Be(item);
    }

    [Fact]
    public void TryEnqueue_NullItem_Throws()
    {
        var queue = new BackgroundTaskQueue();

        var act = () => queue.TryEnqueue(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000", "test-job", "correlation-1")]
    [InlineData("11111111-1111-1111-1111-111111111111", " ", "correlation-1")]
    [InlineData("11111111-1111-1111-1111-111111111111", "test-job", "")]
    public void TryEnqueue_IncompleteItem_ThrowsAndQueuesNothing(
        string jobId, string jobType, string correlationId)
    {
        var queue = new BackgroundTaskQueue();

        var act = () => queue.TryEnqueue(
            new BackgroundWorkItem(Guid.Parse(jobId), jobType, correlationId));

        act.Should().Throw<ArgumentException>();
        queue.Count.Should().Be(0);
    }

    [Fact]
    public void Constructor_CapacityBelowOne_Throws()
    {
        var act = () => new BackgroundTaskQueue(capacity: 0);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void TryEnqueue_AfterCompleteAdding_ReturnsFalse()
    {
        var queue = new BackgroundTaskQueue();

        queue.CompleteAdding();

        queue.TryEnqueue(CreateItem()).Should().BeFalse();
    }

    [Fact]
    public async Task CompleteAdding_WithConcurrentProducers_AcceptsNothingAfterItReturns()
    {
        // The assertion holds for every thread interleaving, so this cannot fail
        // because of timing. Repeating it makes an uncoordinated enqueue show up.
        const int rounds = 200;
        const int producerCount = 4;

        for (var round = 0; round < rounds; round++)
        {
            var queue = new BackgroundTaskQueue(capacity: 100_000);
            var item = CreateItem();
            var producers = Enumerable.Range(0, producerCount)
                .Select(_ => Task.Run(() =>
                {
                    var accepted = 0;
                    while (queue.TryEnqueue(item))
                    {
                        accepted++;
                    }

                    return accepted;
                }))
                .ToArray();
            SpinWait.SpinUntil(() => queue.Count > 0, Timeout).Should().BeTrue();

            queue.CompleteAdding();
            var countAtCompletion = queue.Count;

            var acceptedCounts = await Task.WhenAll(producers).WaitAsync(Timeout);
            queue.Count.Should().Be(countAtCompletion, "no job may be accepted after completion");
            acceptedCounts.Sum().Should().Be(countAtCompletion);
        }
    }
}
