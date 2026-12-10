using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace Quotes.Tests.Integration;

public class CollectionRepositoryTests
{
    [Fact]
    public async Task DeleteAsync_WhenCollectionDoesNotExist_ReturnsFalse()
    {
        // Arrange
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var dbContext = new ApplicationDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        var repository = new CollectionRepository(
            dbContext,
            NullLogger<CollectionRepository>.Instance);

        // Act
        var result = await repository.DeleteAsync(
            999,
            CancellationToken.None);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public async Task DeleteAsync_WhenCollectionExists_DeletesCollectionAndReturnsTrue()
    {
        // Arrange
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var dbContext = new ApplicationDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        var collection = new Collection("Favorites", 1);
        dbContext.Collections.Add(collection);
        await dbContext.SaveChangesAsync();

        var repository = new CollectionRepository(
            dbContext,
            NullLogger<CollectionRepository>.Instance);

        // Act
        var result = await repository.DeleteAsync(
            collection.Id,
            CancellationToken.None);

        // Assert
        Assert.True(result);

        var deletedCollection = await dbContext.Collections
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(item => item.Id == collection.Id);

        Assert.Null(deletedCollection);
    }
}
