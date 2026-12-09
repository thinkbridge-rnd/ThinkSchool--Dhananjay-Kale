
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Tests;

public enum CancellationPoint
{
    GetById,
    Add,
    Update
}

public sealed class CancellationTestCollectionRepository : ICollectionRepository
{
    private readonly CancellationPoint _cancellationPoint;

    public TaskCompletionSource RequestStarted { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource CancellationObserved { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public CancellationTestCollectionRepository(CancellationPoint cancellationPoint)
    {
        _cancellationPoint = cancellationPoint;
    }

    private async Task WaitForCancellationAsync(CancellationToken cancellationToken)
    {
        RequestStarted.TrySetResult();

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            CancellationObserved.TrySetResult();
            throw;
        }
    }

    public async Task<Collection?> GetByIdAsync(
    int id,
    CancellationToken cancellationToken)
    {
        if (_cancellationPoint == CancellationPoint.GetById)
        {
            await WaitForCancellationAsync(cancellationToken);
        }

        var collection = new Collection("Test Collection", 1);

        // Add an item so the delete endpoint can remove it.
        collection.AddItem(999, DateTime.UtcNow);

        return collection;
    }

    public async Task<Collection> AddAsync(
        Collection collection,
        CancellationToken cancellationToken)
    {
        if (_cancellationPoint == CancellationPoint.Add)
        {
            await WaitForCancellationAsync(cancellationToken);
        }

        return collection;
    }

    public async Task UpdateAsync(
        Collection collection,
        CancellationToken cancellationToken)
    {
        if (_cancellationPoint == CancellationPoint.Update)
        {
            await WaitForCancellationAsync(cancellationToken);
        }
    }

    public Task<bool> DeleteAsync(
        int id,
        CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }
}
