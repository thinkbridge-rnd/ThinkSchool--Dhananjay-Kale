
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Tests;

public sealed class BlockingCollectionRepository : ICollectionRepository
{
    private readonly TaskCompletionSource _requestStarted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TaskCompletionSource _cancellationObserved =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task WaitUntilRequestStartedAsync(TimeSpan timeout) =>
        _requestStarted.Task.WaitAsync(timeout);

    public Task WaitUntilCancellationObservedAsync(TimeSpan timeout) =>
        _cancellationObserved.Task.WaitAsync(timeout);

    public async Task<Collection?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken)
    {
        _requestStarted.TrySetResult();

        try
        {
            await Task.Delay(
                Timeout.InfiniteTimeSpan,
                cancellationToken);

            return null;
        }
        catch (OperationCanceledException)
        {
            _cancellationObserved.TrySetResult();
            throw;
        }
    }

    public Task<Collection> AddAsync(
        Collection collection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(collection);
    }

    public Task UpdateAsync(
        Collection collection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public Task<bool> DeleteAsync(
        int id,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }
}
