using CollectionsApi.Data;
using CollectionsApi.Domain;
using Microsoft.EntityFrameworkCore;

namespace CollectionsApi.Repositories;

public sealed class CollectionRepository : ICollectionRepository
{
    private readonly ApplicationDbContext _dbContext;
    private readonly ILogger<CollectionRepository> _logger;

    // Constructor injection: the container supplies both dependencies.
    public CollectionRepository(
        ApplicationDbContext dbContext,
        ILogger<CollectionRepository> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    // Owned items are always loaded together with their collection.
    public Task<Collection?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
        _dbContext.Collections.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public async Task AddAsync(Collection collection, CancellationToken cancellationToken)
    {
        _dbContext.Collections.Add(collection);
        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Created collection {CollectionId}", collection.Id);
    }

    public async Task UpdateAsync(Collection collection, CancellationToken cancellationToken)
    {
        // Change tracking works out which items were added or removed. An untracked
        // collection would silently save nothing, so reject it.
        if (_dbContext.Entry(collection).State == EntityState.Detached)
            throw new InvalidOperationException(
                "The collection must be loaded by this repository before it can be updated.");

        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Updated collection {CollectionId}", collection.Id);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        var collection = await GetByIdAsync(id, cancellationToken);

        if (collection is null)
            return false;

        _dbContext.Collections.Remove(collection);
        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Deleted collection {CollectionId}", id);

        return true;
    }
}
