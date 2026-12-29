using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuotesApi.Abstractions;
using QuotesApi.Abstractions.BackgroundJobs;
using QuotesApi.BackgroundJobs;

namespace Quotes.Tests.Unit;

/// <summary>
/// Runs the real worker and queue with a fake job. Tests wait on signals, and
/// the timeout only limits how long a broken test can hang.
/// </summary>
public class QueuedBackgroundServiceTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static BackgroundWorkItem CreateItem(string jobType = IQuoteReportJob.JobType) =>
        new(Guid.NewGuid(), jobType, "correlation-1");

    [Fact]
    public async Task Worker_SeveralQueuedJobs_ProcessesThemInOrderOneAtATime()
    {
        // Arrange
        BackgroundWorkItem[] items = [CreateItem(), CreateItem(), CreateItem()];
        var processed = new ConcurrentQueue<BackgroundWorkItem>();
        var allProcessed = NewSignal();
        var running = 0;
        var maxRunning = 0;
        await using var host = new WorkerHost(async (item, _) =>
        {
            maxRunning = Math.Max(maxRunning, Interlocked.Increment(ref running));
            await Task.Yield();
            Interlocked.Decrement(ref running);

            processed.Enqueue(item);
            if (processed.Count == items.Length)
            {
                allProcessed.TrySetResult();
            }
        });
        foreach (var item in items)
        {
            host.Queue.TryEnqueue(item);
        }

        // Act
        await host.Worker.StartAsync(CancellationToken.None);
        await allProcessed.Task.WaitAsync(Timeout);

        // Assert
        processed.Should().Equal(items);
        maxRunning.Should().Be(1);
    }

    [Fact]
    public async Task Worker_EachJob_UsesItsOwnScopeAndDisposesIt()
    {
        var processed = 0;
        var bothProcessed = NewSignal();
        await using var host = new WorkerHost((_, _) =>
        {
            if (Interlocked.Increment(ref processed) == 2)
            {
                bothProcessed.TrySetResult();
            }

            return Task.CompletedTask;
        });
        host.Queue.TryEnqueue(CreateItem());
        host.Queue.TryEnqueue(CreateItem());

        await host.Worker.StartAsync(CancellationToken.None);
        await bothProcessed.Task.WaitAsync(Timeout);
        await host.Worker.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        // The fake job is registered as scoped: one instance per scope.
        host.JobInstances.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        host.JobInstances.Should().OnlyContain(job => job.IsDisposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a cancellation that is not caused by shutdown is a failure too
    public async Task Worker_JobThrows_LogsErrorAndContinuesWithNextJob(bool throwCancellation)
    {
        var failing = CreateItem();
        var next = CreateItem();
        var nextProcessed = NewSignal();
        await using var host = new WorkerHost((item, _) =>
        {
            if (item == failing)
            {
                throw throwCancellation
                    ? new OperationCanceledException("not a shutdown")
                    : new InvalidOperationException("job failed");
            }

            nextProcessed.TrySetResult();
            return Task.CompletedTask;
        });
        host.Queue.TryEnqueue(failing);
        host.Queue.TryEnqueue(next);

        await host.Worker.StartAsync(CancellationToken.None);
        await nextProcessed.Task.WaitAsync(Timeout);

        host.Logs.Should().ContainSingle(log => log.Level == LogLevel.Error)
            .Which.Message.Should().Contain(failing.JobId.ToString());
    }

    [Fact]
    public async Task Worker_UnknownJobType_LogsErrorAndContinuesWithNextJob()
    {
        var nextProcessed = NewSignal();
        await using var host = new WorkerHost((_, _) =>
        {
            nextProcessed.TrySetResult();
            return Task.CompletedTask;
        });
        host.Queue.TryEnqueue(CreateItem("unknown-job"));
        host.Queue.TryEnqueue(CreateItem());

        await host.Worker.StartAsync(CancellationToken.None);
        await nextProcessed.Task.WaitAsync(Timeout);

        host.Logs.Should().ContainSingle(log => log.Level == LogLevel.Error);
    }

    [Theory]
    [InlineData(false)] // the host stops the service
    [InlineData(true)]  // the host announces shutdown, before it stops services
    public async Task Shutdown_WithRunningJob_CancelsItAndStartsNoOtherJob(bool viaApplicationStopping)
    {
        // Arrange: the first job runs until it is cancelled; the second one waits.
        var running = CreateItem();
        var waiting = CreateItem();
        var started = new ConcurrentQueue<BackgroundWorkItem>();
        var firstStarted = NewSignal();
        await using var host = new WorkerHost(async (item, cancellationToken) =>
        {
            started.Enqueue(item);
            firstStarted.TrySetResult();
            await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
        });
        host.Queue.TryEnqueue(running);
        host.Queue.TryEnqueue(waiting);
        await host.Worker.StartAsync(CancellationToken.None);
        await firstStarted.Task.WaitAsync(Timeout);

        // Act
        if (viaApplicationStopping)
        {
            host.Lifetime.StopApplication();
        }
        else
        {
            await host.Worker.StopAsync(CancellationToken.None).WaitAsync(Timeout);
        }

        await host.Worker.ExecuteTask!.WaitAsync(Timeout);

        // Assert
        host.Worker.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
        started.Should().Equal(running);
        host.Queue.Count.Should().Be(1);
        host.Queue.TryEnqueue(CreateItem()).Should().BeFalse("a stopping application accepts no new work");
        host.Logs.Should().NotContain(log => log.Level >= LogLevel.Warning);
        host.Logs.Should().Contain(log => log.Message.Contains("cancelled by application shutdown"));
    }

    [Fact]
    public async Task StopAsync_IdleWorker_StopsCleanly()
    {
        var processed = NewSignal();
        await using var host = new WorkerHost((_, _) =>
        {
            processed.TrySetResult();
            return Task.CompletedTask;
        });
        host.Queue.TryEnqueue(CreateItem());
        await host.Worker.StartAsync(CancellationToken.None);
        await processed.Task.WaitAsync(Timeout); // the worker loop is running

        await host.Worker.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        host.Worker.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
        host.Logs.Should().NotContain(log => log.Level >= LogLevel.Warning);
    }

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class WorkerHost : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly ConcurrentQueue<FakeJob> _jobInstances = new();
        private readonly ListLogger _logger = new();

        public WorkerHost(Func<BackgroundWorkItem, CancellationToken, Task> handler)
        {
            _services = new ServiceCollection()
                .AddScoped<IQuoteReportJob>(_ =>
                {
                    var job = new FakeJob(handler);
                    _jobInstances.Enqueue(job);
                    return job;
                })
                .BuildServiceProvider(validateScopes: true);

            Worker = new QueuedBackgroundService(
                Queue,
                _services.GetRequiredService<IServiceScopeFactory>(),
                Lifetime,
                _logger);
        }

        public BackgroundTaskQueue Queue { get; } = new();
        public FakeLifetime Lifetime { get; } = new();
        public QueuedBackgroundService Worker { get; }
        public IReadOnlyList<FakeJob> JobInstances => _jobInstances.ToArray();
        public IReadOnlyList<(LogLevel Level, string Message)> Logs => _logger.Entries.ToArray();

        public async ValueTask DisposeAsync()
        {
            await Worker.StopAsync(CancellationToken.None).WaitAsync(Timeout);
            Worker.Dispose();
            await _services.DisposeAsync();
        }
    }

    private sealed class FakeJob(Func<BackgroundWorkItem, CancellationToken, Task> handler)
        : IQuoteReportJob, IDisposable
    {
        public bool IsDisposed { get; private set; }

        public Task ExecuteAsync(BackgroundWorkItem workItem, CancellationToken cancellationToken) =>
            handler(workItem, cancellationToken);

        public void Dispose() => IsDisposed = true;
    }

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        private readonly CancellationTokenSource _stopping = new();

        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => _stopping.Token;
        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => _stopping.Cancel();
    }

    private sealed class ListLogger : ILogger<QueuedBackgroundService>
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, formatter(state, exception)));
    }
}
