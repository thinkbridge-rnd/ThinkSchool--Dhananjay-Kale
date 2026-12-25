
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Quotes.Tests.Integration.Support;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace Quotes.Tests.Integration;

[Collection("SQL Server collection")]
public sealed class CollectionRepositoryTests : IAsyncLifetime
{
    private readonly MsSqlContainerFixture _fixture;
    private SqlServerTestDatabase? _database;
    private IntegrationWebApplicationFactory? _factory;

    public CollectionRepositoryTests(MsSqlContainerFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _database = await SqlServerTestDatabase.CreateAsync(_fixture);

        _factory = new IntegrationWebApplicationFactory(
            _database.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        _factory?.Dispose();

        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    [Fact]
    public async Task DeleteAsync_WhenCollectionDoesNotExist_ReturnsFalse()
    {
        var factory = _factory!;

        var result = await factory.WithDbContextAsync(async dbContext =>
        {
            var repository = new CollectionRepository(
                dbContext,
                NullLogger<CollectionRepository>.Instance);

            return await repository.DeleteAsync(
                999,
                CancellationToken.None);
        });

        Assert.False(result);
    }

    [Fact]
    public async Task DeleteAsync_WhenCollectionExists_DeletesCollectionAndReturnsTrue()
    {
        var factory = _factory!;
        var ownerId = await factory.GetUserIdAsync();

        var collectionId = await factory.WithDbContextAsync(async dbContext =>
        {
            var collection = new Collection("Favorites", ownerId);

            dbContext.Collections.Add(collection);
            await dbContext.SaveChangesAsync();

            return collection.Id;
        });

        var result = await factory.WithDbContextAsync(async dbContext =>
        {
            var repository = new CollectionRepository(
                dbContext,
                NullLogger<CollectionRepository>.Instance);

            return await repository.DeleteAsync(
                collectionId,
                CancellationToken.None);
        });

        Assert.True(result);

        var deletedCollection = await factory.WithDbContextAsync(
            dbContext => dbContext.Collections
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(item => item.Id == collectionId));

        Assert.Null(deletedCollection);
    }
}
