
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Support;
using QuotesApi.Contracts;

namespace Quotes.Tests.Integration;

[Collection("SQL Server collection")]
public sealed class DatabaseIntegrationTests
{
    private readonly MsSqlContainerFixture _fixture;

    public DatabaseIntegrationTests(MsSqlContainerFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task SeparateFactories_DoNotShareData()
    {
        // Create two independent databases inside the same SQL Server container.
        await using var databaseA =
            await SqlServerTestDatabase.CreateAsync(_fixture);

        await using var databaseB =
            await SqlServerTestDatabase.CreateAsync(_fixture);

        // Each application factory connects to its own database.
        using var factoryA =
            new IntegrationWebApplicationFactory(databaseA.ConnectionString);

        using var factoryB =
            new IntegrationWebApplicationFactory(databaseB.ConnectionString);

        // Create authenticated clients for both applications.
        var (clientA, _) = await factoryA.CreateAuthenticatedClientAsync();
        var (clientB, _) = await factoryB.CreateAuthenticatedClientAsync();

        using var disposeA = clientA;
        using var disposeB = clientB;

        // Application A creates data.
        var quoteA = await clientA.CreateQuoteAsync(author: "Only In A");
        await clientA.CreateCollectionAsync("Collection In A");

        // Application B must not see Application A's quote.
        var pageB =
            await clientB.GetFromJsonAsync<QuotePageResponse>("/api/quotes");

        Assert.Equal(0, pageB!.TotalCount);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await clientB.GetAsync($"/api/quotes/{quoteA.Id}")).StatusCode);

        // Verify Application B has only its own data.
        var (quotesInB, collectionsInB, tokensInB) =
            await factoryB.WithDbContextAsync(async db => (
                await db.Quotes.IgnoreQueryFilters().CountAsync(),
                await db.Collections.CountAsync(),
                await db.RefreshTokens.CountAsync()));

        Assert.Equal(0, quotesInB);
        Assert.Equal(0, collectionsInB);
        Assert.Equal(1, tokensInB);

        // Verify the reverse direction: Application B's data
        // must not appear in Application A's database.
        await clientB.CreateQuoteAsync(author: "Only In B");

        var authorsInA = await factoryA.WithDbContextAsync(db =>
            db.Quotes.IgnoreQueryFilters()
                .Select(quote => quote.Author)
                .ToArrayAsync());

        Assert.Equal(["Only In A"], authorsInA);
    }
}
