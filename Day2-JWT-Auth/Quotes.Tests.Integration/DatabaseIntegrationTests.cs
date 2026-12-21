using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Support;
using QuotesApi.Contracts;

namespace Quotes.Tests.Integration;

/// <summary>
/// Proves the schema comes from the real EF Core migrations (applied by
/// Program at start-up) and that every factory gets its own database.
/// </summary>
public sealed class DatabaseIntegrationTests
{
    // Listed explicitly so a deleted or renamed migration fails this test,
    // which comparing against GetMigrations() alone would not catch.
    private static readonly string[] ExpectedMigrations =
    [
        "20261207062422_InitialCreate",
        "20261208060812_AddCollections",
        "20261208061313_FixCollectionItemQuoteId",
        "20261208122807_QuoteRichModel",
        "20261208140749_AddUsers",
        "20261209073435_AddRefreshTokens"
    ];

    [Fact]
    public async Task ApplicationStartup_AppliesEveryMigrationInOrder_NoPendingMigrationsOrModelChanges()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient(); // starts the host, which runs MigrateAsync

        await factory.WithDbContextAsync(async db =>
        {
            var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();

            Assert.Equal(ExpectedMigrations, applied);
            Assert.Equal(db.Database.GetMigrations().ToArray(), applied);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.False(
                db.Database.HasPendingModelChanges(),
                "The EF model has changes that no migration captures.");

            var tables = await db.Database
                .SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_master WHERE type = 'table'")
                .ToListAsync();

            Assert.Superset(
                new HashSet<string>
                {
                    "__EFMigrationsHistory", "Quotes", "Collections",
                    "CollectionItems", "Users", "RefreshTokens"
                },
                tables.ToHashSet());
        });
    }

    [Fact]
    public async Task Factory_UsesPrivateInMemoryConnection_NotProductionDatabase()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        await factory.WithDbContextAsync(async db =>
        {
            Assert.Equal("Microsoft.EntityFrameworkCore.Sqlite", db.Database.ProviderName);

            // The app's context runs on exactly the connection object this factory owns.
            Assert.Same(factory.SqliteConnection, db.Database.GetDbConnection());
            var connection = factory.SqliteConnection!;
            Assert.Equal(
                ":memory:",
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connection.ConnectionString).DataSource);
            // SQLite reports no backing file for an in-memory database.
            Assert.Equal(string.Empty, connection.DataSource);

            // The development seeder ran against it, and nothing else is there.
            Assert.Equal(
                [IntegrationWebApplicationFactory.TestEmail],
                await db.Users.Select(user => user.Email).ToArrayAsync());
            await Task.CompletedTask;
        });
    }

    [Fact]
    public async Task SeparateFactories_DoNotShareData()
    {
        // Both factories are alive at the same time.
        using var factoryA = new IntegrationWebApplicationFactory();
        using var factoryB = new IntegrationWebApplicationFactory();
        var (clientA, _) = await factoryA.CreateAuthenticatedClientAsync();
        var (clientB, _) = await factoryB.CreateAuthenticatedClientAsync();
        using var disposeA = clientA;
        using var disposeB = clientB;

        var quoteA = await clientA.CreateQuoteAsync(author: "Only In A");
        await clientA.CreateCollectionAsync("Collection In A");

        // B sees nothing that A wrote, over HTTP and in its database.
        var pageB = await clientB.GetFromJsonAsync<QuotePageResponse>("/api/quotes");
        Assert.Equal(0, pageB!.TotalCount);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/api/quotes/{quoteA.Id}")).StatusCode);

        var (quotesInB, collectionsInB, tokensInB) = await factoryB.WithDbContextAsync(async db => (
            await db.Quotes.IgnoreQueryFilters().CountAsync(),
            await db.Collections.CountAsync(),
            await db.RefreshTokens.CountAsync()));
        Assert.Equal(0, quotesInB);
        Assert.Equal(0, collectionsInB);
        Assert.Equal(1, tokensInB); // only B's own login

        // And the reverse direction.
        await clientB.CreateQuoteAsync(author: "Only In B");
        var authorsInA = await factoryA.WithDbContextAsync(db =>
            db.Quotes.IgnoreQueryFilters().Select(quote => quote.Author).ToArrayAsync());
        Assert.Equal(["Only In A"], authorsInA);
    }
}
