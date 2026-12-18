using CollectionsApi.Data;
using CollectionsApi.DependencyInjection;
using CollectionsApi.Domain;
using CollectionsApi.Repositories;
using CollectionsApi.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CollectionsApi.Tests.Repositories;

/// <summary>
/// The repository comes from the container, using the API's own registrations. Each step uses
/// a new scope, and so a new DbContext: results come from SQLite, not the change tracker.
/// </summary>
public sealed class CollectionRepositoryTests : IAsyncLifetime
{
    private static readonly DateTimeOffset AddedAt = new(2026, 12, 18, 10, 30, 0, TimeSpan.Zero);

    private readonly SqliteTestDatabase _database = new();
    private readonly ServiceProvider _provider;

    public CollectionRepositoryTests()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Collections"] = _database.ConnectionString
            })
            .Build();

        _provider = new ServiceCollection()
            .AddLogging()
            .AddCollectionServices(configuration)
            .BuildServiceProvider(validateScopes: true);
    }

    public async Task InitializeAsync()
    {
        await using var scope = _provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        _database.Dispose();
    }

    private async Task<T> WithRepositoryAsync<T>(Func<ICollectionRepository, Task<T>> action)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ICollectionRepository>());
    }

    private Task<int> SaveNewAsync(params int[] quoteIds) =>
        WithRepositoryAsync(async repository =>
        {
            var collection = new Collection("Favourites", 7);

            foreach (var quoteId in quoteIds)
                collection.AddItem(quoteId, AddedAt);

            await repository.AddAsync(collection, CancellationToken.None);
            return collection.Id;
        });

    private Task<Collection?> LoadAsync(int id) =>
        WithRepositoryAsync(repository => repository.GetByIdAsync(id, CancellationToken.None));

    private async Task<long> CountItemRowsAsync()
    {
        await using var connection = new SqliteConnection(_database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM CollectionItems";
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task AddAsync_ThenGetByIdAsync_ReturnsCollectionWithItems()
    {
        var id = await SaveNewAsync(10, 20);

        var loaded = await LoadAsync(id);

        Assert.NotNull(loaded);
        Assert.Equal("Favourites", loaded.Name);
        Assert.Equal(7, loaded.OwnerId);
        Assert.Equal([10, 20], loaded.Items.Select(item => item.QuoteId).Order());
        Assert.All(loaded.Items, item => Assert.Equal(AddedAt, item.AddedAt));
        Assert.Equal(2, await CountItemRowsAsync());
    }

    /// <summary>
    /// Constructor injection: the repository is given its scope's own DbContext, so it saves a
    /// collection that was added to that context directly.
    /// </summary>
    [Fact]
    public async Task Repository_IsConstructedWithTheDbContextOfItsScope()
    {
        var collection = new Collection("Favourites", 7);

        await using (var scope = _provider.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Add(collection);
            await scope.ServiceProvider.GetRequiredService<ICollectionRepository>()
                .UpdateAsync(collection, CancellationToken.None);
        }

        Assert.NotNull(await LoadAsync(collection.Id));
    }

    [Fact]
    public async Task GetByIdAsync_WithUnknownId_ReturnsNull()
    {
        Assert.Null(await LoadAsync(999));
    }

    [Fact]
    public async Task UpdateAsync_PersistsAddedAndRemovedItems()
    {
        var id = await SaveNewAsync(10, 20);

        await WithRepositoryAsync(async repository =>
        {
            var collection = await repository.GetByIdAsync(id, CancellationToken.None);
            collection!.RemoveItem(10);
            collection.AddItem(30, AddedAt);
            await repository.UpdateAsync(collection, CancellationToken.None);
            return true;
        });

        var loaded = await LoadAsync(id);
        Assert.Equal([20, 30], loaded!.Items.Select(item => item.QuoteId).Order());
        Assert.Equal(2, await CountItemRowsAsync());
    }

    [Fact]
    public async Task UpdateAsync_WithUntrackedCollection_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            WithRepositoryAsync(async repository =>
            {
                await repository.UpdateAsync(
                    new Collection("Favourites", 7), CancellationToken.None);
                return true;
            }));
    }

    [Fact]
    public async Task DeleteAsync_RemovesCollectionAndItsItems()
    {
        var id = await SaveNewAsync(10, 20);

        Assert.True(await WithRepositoryAsync(
            repository => repository.DeleteAsync(id, CancellationToken.None)));

        Assert.Null(await LoadAsync(id));
        Assert.Equal(0, await CountItemRowsAsync());
    }

    [Fact]
    public async Task DeleteAsync_WithUnknownId_ReturnsFalse()
    {
        Assert.False(await WithRepositoryAsync(
            repository => repository.DeleteAsync(999, CancellationToken.None)));
    }

    [Fact]
    public async Task SameQuote_CanBelongToDifferentCollections()
    {
        await SaveNewAsync(10);
        await SaveNewAsync(10);

        Assert.Equal(2, await CountItemRowsAsync());
    }

    [Fact]
    public async Task Database_RejectsDuplicateQuoteInSameCollection()
    {
        var id = await SaveNewAsync(10);
        await using var scope = _provider.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Raw SQL bypasses the aggregate to prove that the composite key is enforced.
        var exception = await Assert.ThrowsAsync<SqliteException>(() =>
            dbContext.Database.ExecuteSqlAsync(
                $"INSERT INTO CollectionItems (CollectionId, QuoteId, AddedAt) VALUES ({id}, 10, {AddedAt})"));

        Assert.Contains("UNIQUE constraint failed", exception.Message);
    }
}
