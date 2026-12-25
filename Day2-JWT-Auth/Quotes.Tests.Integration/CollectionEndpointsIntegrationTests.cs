using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Support;
using QuotesApi.Contracts;

namespace Quotes.Tests.Integration;

/// <summary>
/// /api/collections (CollectionsWrite policy on the whole group). Ownership is
/// checked by the endpoints against the JWT "sub" claim. There is no GET
/// collection endpoint, so persisted state is read through the DbContext.
/// Missing-scope and missing-token cases are in AuthorizationIntegrationTests.
/// </summary>
[Collection("SQL Server collection")]
public sealed class CollectionEndpointsIntegrationTests : IAsyncLifetime
{
    private readonly MsSqlContainerFixture _fixture;
    private SqlServerTestDatabase? _database;
    private IntegrationWebApplicationFactory? _factory;

    public CollectionEndpointsIntegrationTests(MsSqlContainerFixture fixture)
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
    private const string DomainProblemTitle = "Invalid collection operation.";

    // ---- POST /api/collections ------------------------------------------------

    [Fact]
    public async Task CreateCollection_WithValidName_ReturnsCreatedOwnedByCaller()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        var response = await client.PostAsJsonAsync("/api/collections", new { name = "  Favourites  " });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CollectionResponse>();
        var ownerId = await factory.GetUserIdAsync();
        Assert.NotNull(body);
        Assert.Equal("Favourites", body.Name); // trimmed
        Assert.Equal(ownerId, body.OwnerId);
        Assert.Empty(body.Items);
        Assert.Equal($"/api/collections/{body.Id}", response.Headers.Location?.OriginalString);

        var stored = await factory.WithDbContextAsync(db =>
            db.Collections.AsNoTracking().SingleAsync(collection => collection.Id == body.Id));
        Assert.Equal("Favourites", stored.Name);
        Assert.Equal(ownerId, stored.OwnerId);
    }

    [Fact]
    public async Task CreateCollection_IgnoresClientSuppliedOwnerId()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        var response = await client.PostRawJsonAsync("/api/collections", "{\"name\":\"Mine\",\"ownerId\":999}");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CollectionResponse>();
        Assert.Equal(await factory.GetUserIdAsync(), body!.OwnerId);
    }

    [Theory]
    [InlineData(2)]  // "ab" after trimming
    [InlineData(81)]
    public async Task CreateCollection_WithInvalidNameLength_ReturnsProblemDetailsAndNoRow(int length)
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        var response = await client.PostAsJsonAsync("/api/collections", new { name = new string('n', length) });

        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest);
        Assert.Equal(DomainProblemTitle, problem.Title);
        Assert.Equal(0, await factory.WithDbContextAsync(db => db.Collections.CountAsync()));
    }

    // Covers the approved [Required] fix on CreateCollectionRequest.Name:
    // these returned 500 (NullReferenceException) before it.
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"name\":null}")]
    public async Task CreateCollection_WithMissingName_ReturnsValidationProblem(string json)
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        var response = await client.PostRawJsonAsync("/api/collections", json);

        await response.AssertValidationProblemAsync("Name");
        Assert.Equal(0, await factory.WithDbContextAsync(db => db.Collections.CountAsync()));
    }

    // ---- POST /api/collections/{id}/items -------------------------------------

    [Fact]
    public async Task AddCollectionItem_WithExistingQuote_ReturnsOkWithFakeClockTimestamp()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;
        var first = await client.CreateQuoteAsync(author: "First");
        var second = await client.CreateQuoteAsync(author: "Second");
        var collection = await client.CreateCollectionAsync();
        var firstAddedAt = factory.Clock.UtcNow.UtcDateTime;

        var response = await client.AddCollectionItemAsync(collection.Id, first.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CollectionResponse>();
        Assert.Equal([new CollectionItemResponse(first.Id, firstAddedAt)], body!.Items);

        // A later add is stamped with the clock's new time, not real time.
        factory.Clock.Advance(TimeSpan.FromHours(3));
        Assert.Equal(HttpStatusCode.OK, (await client.AddCollectionItemAsync(collection.Id, second.Id)).StatusCode);

        Assert.Equal(
            [(collection.Id, first.Id, firstAddedAt), (collection.Id, second.Id, firstAddedAt.AddHours(3))],
            await factory.GetCollectionItemsAsync());
    }

    [Fact]
    public async Task AddCollectionItem_WhenAlreadyPresent_ReturnsProblemDetailsAndKeepsSingleRow()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;
        var quote = await client.CreateQuoteAsync();
        var collection = await client.CreateCollectionAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.AddCollectionItemAsync(collection.Id, quote.Id)).StatusCode);

        var response = await client.AddCollectionItemAsync(collection.Id, quote.Id);

        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest);
        Assert.Equal(DomainProblemTitle, problem.Title);
        Assert.Single(await factory.GetCollectionItemsAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task AddCollectionItem_WithNonPositiveQuoteId_ReturnsProblemDetails(int quoteId)
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;
        var collection = await client.CreateCollectionAsync();

        var response = await client.AddCollectionItemAsync(collection.Id, quoteId);

        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest);
        Assert.Equal(DomainProblemTitle, problem.Title);
        Assert.Empty(await factory.GetCollectionItemsAsync());
    }

    [Fact]
    public async Task AddCollectionItem_WhenCollectionHasFiftyItems_ReturnsProblemDetails()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;
        var collection = await client.CreateCollectionAsync();

        // Fill to the limit directly (50 HTTP round trips add nothing to the test).
        await factory.WithDbContextAsync(async db =>
        {
            var tracked = await db.Collections.SingleAsync(c => c.Id == collection.Id);
            for (var quoteId = 1; quoteId <= 50; quoteId++)
                tracked.AddItem(quoteId, factory.Clock.UtcNow.UtcDateTime);
            await db.SaveChangesAsync();
        });

        var response = await client.AddCollectionItemAsync(collection.Id, 51);

        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest);
        Assert.Equal(DomainProblemTitle, problem.Title);
        Assert.Equal(50, (await factory.GetCollectionItemsAsync()).Count);
    }

    [Fact]
    public async Task AddCollectionItem_ToNonexistentCollection_ReturnsNotFound()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;
        var quote = await client.CreateQuoteAsync();

        var response = await client.AddCollectionItemAsync(int.MaxValue, quote.Id);

        await response.AssertProblemAsync(HttpStatusCode.NotFound);
        Assert.Empty(await factory.GetCollectionItemsAsync());
    }

    // ---- DELETE /api/collections/{id}/items/{quoteId} -------------------------

    [Fact]
    public async Task RemoveCollectionItem_WhenPresent_ReturnsNoContentAndDeletesOnlyThatItem()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;
        var keep = await client.CreateQuoteAsync(author: "Keep");
        var remove = await client.CreateQuoteAsync(author: "Remove");
        var collection = await client.CreateCollectionAsync();
        await client.AddCollectionItemAsync(collection.Id, keep.Id);
        await client.AddCollectionItemAsync(collection.Id, remove.Id);

        var response = await client.RemoveCollectionItemAsync(collection.Id, remove.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var remaining = Assert.Single(await factory.GetCollectionItemsAsync());
        Assert.Equal((collection.Id, keep.Id), (remaining.CollectionId, remaining.QuoteId));
    }

    [Fact]
    public async Task RemoveCollectionItem_WhenNotInCollection_ReturnsProblemDetails()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;
        var inCollection = await client.CreateQuoteAsync();
        var notInCollection = await client.CreateQuoteAsync();
        var collection = await client.CreateCollectionAsync();
        await client.AddCollectionItemAsync(collection.Id, inCollection.Id);

        var response = await client.RemoveCollectionItemAsync(collection.Id, notInCollection.Id);

        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest);
        Assert.Equal(DomainProblemTitle, problem.Title);
        Assert.Single(await factory.GetCollectionItemsAsync());
    }

    [Fact]
    public async Task RemoveCollectionItem_FromNonexistentCollection_ReturnsNotFound()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        var response = await client.RemoveCollectionItemAsync(int.MaxValue, 1);

        await response.AssertProblemAsync(HttpStatusCode.NotFound);
    }

    // ---- Ownership (two real users, both signed in through /api/auth/login) ---

    [Fact]
    public async Task AddCollectionItem_AsDifferentUser_ReturnsForbiddenAndLeavesCollectionUnchanged()
    {
        var factory = _factory!;
        var (owner, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = owner;
        var quote = await owner.CreateQuoteAsync();
        var collection = await owner.CreateCollectionAsync("Owner Only");
        await factory.CreateUserAsync(TestData.SecondUserEmail, TestData.SecondUserPassword);
        var (intruder, _) = await factory.CreateAuthenticatedClientAsync(TestData.SecondUserEmail, TestData.SecondUserPassword);
        using var disposeAtEnd2 = intruder;

        var response = await intruder.AddCollectionItemAsync(collection.Id, quote.Id);

        await response.AssertProblemAsync(HttpStatusCode.Forbidden);
        Assert.Empty(await factory.GetCollectionItemsAsync());
    }

    [Fact]
    public async Task RemoveCollectionItem_AsDifferentUser_ReturnsForbiddenAndItemRemains()
    {
        var factory = _factory!;
        var (owner, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = owner;
        var quote = await owner.CreateQuoteAsync();
        var collection = await owner.CreateCollectionAsync("Owner Only");
        Assert.Equal(HttpStatusCode.OK, (await owner.AddCollectionItemAsync(collection.Id, quote.Id)).StatusCode);
        await factory.CreateUserAsync(TestData.SecondUserEmail, TestData.SecondUserPassword);
        var (intruder, _) = await factory.CreateAuthenticatedClientAsync(TestData.SecondUserEmail, TestData.SecondUserPassword);
        using var disposeAtEnd2 = intruder;

        var response = await intruder.RemoveCollectionItemAsync(collection.Id, quote.Id);

        await response.AssertProblemAsync(HttpStatusCode.Forbidden);
        var item = Assert.Single(await factory.GetCollectionItemsAsync());
        Assert.Equal((collection.Id, quote.Id), (item.CollectionId, item.QuoteId));
    }
}
