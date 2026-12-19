using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace QuotesApi.Tests;

/// <summary>
/// EF Core command interceptor that, once armed, blocks the first matching
/// <see cref="ReaderExecutingAsync"/> call until the <see cref="CancellationToken"/>
/// handed to EF Core is cancelled. Because the token observed here is the one EF Core
/// received from the repository, a cancellation seen here proves the HTTP request's
/// abort token flowed endpoint -> repository -> EF Core.
/// </summary>
/// <remarks>
/// Every <see cref="Arm"/> call returns a fresh <see cref="BlockingReaderProbe"/> with its
/// own signals, so a single interceptor instance can be safely shared by a class fixture
/// without signals leaking from one test into another.
/// </remarks>
public sealed class BlockingReaderInterceptor : DbCommandInterceptor
{
    // Upper bound on how long a command is held if cancellation never arrives
    // (i.e. the token was not propagated). Keeps a broken pipeline from hanging the host.
    private static readonly TimeSpan MaximumBlockDuration = TimeSpan.FromSeconds(15);

    private BlockingReaderProbe? _armedProbe;

    /// <summary>
    /// Arms the interceptor to block the next reader command whose SQL contains
    /// <paramref name="commandTextMarker"/>. Dispose the returned probe to disarm.
    /// </summary>
    public BlockingReaderProbe Arm(string commandTextMarker)
    {
        var probe = new BlockingReaderProbe(this, commandTextMarker);

        if (Interlocked.CompareExchange(ref _armedProbe, probe, null) is not null)
        {
            throw new InvalidOperationException(
                "The interceptor is already armed. Dispose the previous probe first.");
        }

        return probe;
    }

    internal void Disarm(BlockingReaderProbe probe) =>
        Interlocked.CompareExchange(ref _armedProbe, null, probe);

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        var probe = Volatile.Read(ref _armedProbe);

        // Only one command is captured per arm: claim the probe atomically.
        if (probe is null
            || !command.CommandText.Contains(probe.CommandTextMarker, StringComparison.Ordinal)
            || Interlocked.CompareExchange(ref _armedProbe, null, probe) != probe)
        {
            return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        probe.MarkCommandStarted(command.CommandText, cancellationToken.CanBeCanceled);

        try
        {
            await Task.Delay(MaximumBlockDuration, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            probe.MarkCancellationObserved();
            throw;
        }

        // Cancellation never arrived: let the command run so the request can finish.
        probe.MarkCompletedWithoutCancellation();
        return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}

/// <summary>
/// Per-test signals raised by <see cref="BlockingReaderInterceptor"/>.
/// </summary>
public sealed class BlockingReaderProbe : IDisposable
{
    private readonly BlockingReaderInterceptor _owner;

    private readonly TaskCompletionSource<bool> _commandStarted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TaskCompletionSource _cancellationObserved =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal BlockingReaderProbe(BlockingReaderInterceptor owner, string commandTextMarker)
    {
        _owner = owner;
        CommandTextMarker = commandTextMarker;
    }

    public string CommandTextMarker { get; }

    /// <summary>SQL of the intercepted command, once it has started.</summary>
    public string? InterceptedCommandText { get; private set; }

    /// <summary>
    /// Completes when the intercepted command starts. The result says whether the
    /// token EF Core received can be cancelled (false means CancellationToken.None).
    /// </summary>
    public Task<bool> WaitUntilCommandStartedAsync(TimeSpan timeout) =>
        _commandStarted.Task.WaitAsync(timeout);

    /// <summary>Completes when the interceptor observes cancellation of EF Core's token.</summary>
    public Task WaitUntilCancellationObservedAsync(TimeSpan timeout) =>
        _cancellationObserved.Task.WaitAsync(timeout);

    internal void MarkCommandStarted(string commandText, bool tokenCanBeCanceled)
    {
        InterceptedCommandText = commandText;
        _commandStarted.TrySetResult(tokenCanBeCanceled);
    }

    internal void MarkCancellationObserved() => _cancellationObserved.TrySetResult();

    internal void MarkCompletedWithoutCancellation() =>
        _cancellationObserved.TrySetException(new InvalidOperationException(
            "The intercepted EF Core command was never cancelled."));

    public void Dispose() => _owner.Disarm(this);
}
