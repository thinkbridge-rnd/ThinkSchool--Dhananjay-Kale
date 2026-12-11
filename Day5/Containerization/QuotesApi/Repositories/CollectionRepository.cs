
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

public sealed class CollectionRepository(
    ApplicationDbContext dbContext,
    ILogger<CollectionRepository> logger)
    : ICollectionRepository
{
    public async Task<Collection?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken)
    {
        return await dbContext.Collections
            .Include(collection => collection.Items)
            .FirstOrDefaultAsync(
                collection => collection.Id == id,
                cancellationToken);
    }

    public async Task<Collection> AddAsync(
        Collection collection,
        CancellationToken cancellationToken)
    {
        dbContext.Collections.Add(collection);

        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Created collection {CollectionId}",
            collection.Id);

        return collection;
    }

    public async Task UpdateAsync(
        Collection collection,
        CancellationToken cancellationToken)
    {
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Updated collection {CollectionId}",
            collection.Id);
    }

    public async Task<bool> DeleteAsync(
        int id,
        CancellationToken cancellationToken)
    {
        var collection = await dbContext.Collections
            .FirstOrDefaultAsync(
                item => item.Id == id,
                cancellationToken);

        if (collection is null)
            return false;

        dbContext.Collections.Remove(collection);

        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Deleted collection {CollectionId}",
            id);

        return true;
    }
}
