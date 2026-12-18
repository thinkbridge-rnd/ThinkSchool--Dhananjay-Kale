using CollectionsApi.Domain;

namespace CollectionsApi.Repositories;

/// <summary>
/// Repository Pattern: hides how collections are stored. It says nothing about which
/// implementation is used; supplying one is the job of dependency injection.
/// </summary>
public interface ICollectionRepository
{
    Task<Collection?> GetByIdAsync(int id, CancellationToken cancellationToken);

    Task AddAsync(Collection collection, CancellationToken cancellationToken);

    /// <summary>Saves changes to a collection returned by <see cref="GetByIdAsync"/>.</summary>
    Task UpdateAsync(Collection collection, CancellationToken cancellationToken);

    /// <returns><c>false</c> when the collection does not exist.</returns>
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken);
}
