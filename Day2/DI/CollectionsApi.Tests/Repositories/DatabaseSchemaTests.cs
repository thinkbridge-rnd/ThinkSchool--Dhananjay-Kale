using CollectionsApi.Data;
using CollectionsApi.Domain;
using CollectionsApi.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace CollectionsApi.Tests.Repositories;

/// <summary>Checks the owned-type mapping and the schema that the migrations create.</summary>
public sealed class DatabaseSchemaTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();
    private readonly ApplicationDbContext _dbContext;

    public DatabaseSchemaTests() =>
        _dbContext = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(_database.ConnectionString)
                .Options);

    public void Dispose()
    {
        _dbContext.Dispose();
        _database.Dispose();
    }

    [Fact]
    public void CollectionItem_IsMappedAsOwnedType()
    {
        var items = _dbContext.Model.FindEntityType(typeof(Collection))!
            .FindNavigation(nameof(Collection.Items))!;
        var item = items.TargetEntityType;

        Assert.True(items.IsCollection);
        Assert.Equal(typeof(CollectionItem), item.ClrType);
        Assert.True(item.IsOwned());
        Assert.Equal(
            ["CollectionId", "QuoteId"], item.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.Equal(["CollectionId"], item.FindOwnership()!.Properties.Select(p => p.Name));
    }

    [Fact]
    public void Migrations_MatchTheModel()
    {
        Assert.NotEmpty(_dbContext.Database.GetMigrations());
        Assert.False(_dbContext.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Migrations_CreateExpectedKeysInDatabase()
    {
        await _dbContext.Database.MigrateAsync();

        Assert.Empty(await _dbContext.Database.GetPendingMigrationsAsync());
        Assert.Equal(["Id"], await QueryAsync(
            "SELECT name AS Value FROM pragma_table_info('Collections') WHERE pk > 0"));
        Assert.Equal(["CollectionId", "QuoteId"], await QueryAsync(
            "SELECT name AS Value FROM pragma_table_info('CollectionItems') WHERE pk > 0 ORDER BY pk"));
        Assert.Equal(["CollectionId -> Collections.Id CASCADE"], await QueryAsync(
            """
            SELECT "from" || ' -> ' || "table" || '.' || "to" || ' ' || on_delete AS Value
            FROM pragma_foreign_key_list('CollectionItems')
            """));
    }

    private Task<List<string>> QueryAsync(string sql) =>
        _dbContext.Database.SqlQueryRaw<string>(sql).ToListAsync();
}
