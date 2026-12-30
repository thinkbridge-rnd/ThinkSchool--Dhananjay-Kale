using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Support;
using QuotesApi.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Repositories;

namespace Quotes.Tests.Integration;

/// <summary>
/// /api/quotes: list and get are anonymous; create, update and delete need the
/// quotes.write scope (401/403 cases live in AuthorizationIntegrationTests).
/// Every test has its own factory, database and HttpClient.
/// </summary>
[Collection("SQL Server collection")]
public sealed class QuoteEndpointsIntegrationTests : IAsyncLifetime
{
    private readonly MsSqlContainerFixture _fixture;
    private SqlServerTestDatabase? _database;
    private IntegrationWebApplicationFactory? _factory;

    public QuoteEndpointsIntegrationTests(MsSqlContainerFixture fixture)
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
    // ---- GET /api/quotes ----------------------------------------------------

    [Fact]
    public async Task GetQuotes_WithEmptyDatabase_ReturnsEmptyFirstPage()
    {
        var factory = _factory!;
        using var client = factory.CreateClient(); // anonymous

        var response = await client.GetAsync("/api/quotes");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<QuotePageResponse>();
        Assert.Empty(page!.Items);
        Assert.Equal(1, page.Page);
        Assert.Equal(20, page.Size);
        Assert.Equal(0, page.TotalCount);
    }

    [Fact]
    public async Task GetQuotes_WithPageAndSize_ReturnsRequestedSliceInIdOrder()
    {
        var factory = _factory!;
        var (authed, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = authed;
        await authed.CreateQuoteAsync(author: "First");
        await authed.CreateQuoteAsync(author: "Second");
        var third = await authed.CreateQuoteAsync(author: "Third");
        using var anonymous = factory.CreateClient();

        var page = await anonymous.GetFromJsonAsync<QuotePageResponse>("/api/quotes?page=2&size=2");

        Assert.Equal(2, page!.Page);
        Assert.Equal(2, page.Size);
        Assert.Equal(3, page.TotalCount);
        Assert.Equal([third], page.Items);
    }

    [Theory]
    [InlineData("page=0", "page")]
    [InlineData("size=0", "size")]
    [InlineData("size=101", "size")]
    public async Task GetQuotes_WithInvalidPaging_ReturnsValidationProblem(string query, string field)
    {
        var factory = _factory!;
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/quotes?{query}");

        await response.AssertValidationProblemAsync(field);
    }

    // ---- GET /api/quotes/{id} -----------------------------------------------

    [Fact]
    public async Task GetQuoteById_WithExistingQuote_ReturnsQuote()
    {
        var factory = _factory!;
        var (authed, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = authed;
        var created = await authed.CreateQuoteAsync("Ada Lovelace", "That brain of mine is something more than merely mortal.");
        using var anonymous = factory.CreateClient();

        var response = await anonymous.GetAsync($"/api/quotes/{created.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(created, await response.Content.ReadFromJsonAsync<QuoteResponse>());
    }

    [Fact]
    public async Task GetQuoteById_WithMissingId_Returns404()
    {
        var factory = _factory!;
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/quotes/{int.MaxValue}");

        await response.AssertProblemAsync(HttpStatusCode.NotFound);
    }

    // ---- POST /api/quotes ---------------------------------------------------

    // Mentor deliverable: happy path.
    [Fact]
    public async Task CreateQuote_WithValidData_Returns201Created()
    {
        // Arrange: real host, private SQL Server database, real login.
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", new
        {
            author = "  Integration   Test Author ",
            text = "Integration testing verifies the complete application."
        });

        // Assert: status, Location, body (author normalized by the domain)...
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<QuoteResponse>();
        Assert.NotNull(body);
        Assert.True(body.Id > 0);
        Assert.Equal("Integration Test Author", body.Author);
        Assert.Equal("Integration testing verifies the complete application.", body.Text);
        Assert.Equal($"/api/quotes/{body.Id}", response.Headers.Location?.OriginalString);

        // ...and the row really was persisted.
        var stored = await factory.WithDbContextAsync(db =>
            db.Quotes.AsNoTracking().SingleAsync(quote => quote.Id == body.Id));
        Assert.Equal(body.Author, stored.Author);
        Assert.Equal(body.Text, stored.Text);
        Assert.False(stored.IsDeleted);
    }

    // Mentor deliverable: error path.
    [Fact]
    public async Task CreateQuote_WithInvalidAuthor_Returns400ProblemDetails()
    {
        // Arrange
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        // Act: whitespace-only author fails Quote.Create domain validation.
        var response = await client.PostAsJsonAsync("/api/quotes", new
        {
            author = "   ",
            text = "This request should fail validation."
        });

        // Assert: 400 application/problem+json with an error for Author only...
        await response.AssertValidationProblemAsync("Author");

        // ...and nothing was written.
        Assert.Equal(0, await factory.WithDbContextAsync(db =>
            db.Quotes.IgnoreQueryFilters().CountAsync()));
    }

    [Fact]
    public async Task CreateQuote_WithInvalidText_ReturnsValidationProblemAndNoRow()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        // Punctuation only: no letter or digit.
        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Someone", text = "..." });

        await response.AssertValidationProblemAsync("Text");
        Assert.Equal(0, await factory.WithDbContextAsync(db =>
            db.Quotes.IgnoreQueryFilters().CountAsync()));
    }

    // ---- PUT /api/quotes/{id} -----------------------------------------------

    [Fact]
    public async Task UpdateQuote_WithValidToken_ChangesAuthor()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;
        var created = await client.CreateQuoteAsync();

        var response = await client.PutAsJsonAsync($"/api/quotes/{created.Id}", new { author = "Updated Author" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var fetched = await client.GetFromJsonAsync<QuoteResponse>($"/api/quotes/{created.Id}");
        Assert.Equal(created with { Author = "Updated Author" }, fetched);

        var stored = await factory.WithDbContextAsync(db =>
            db.Quotes.AsNoTracking().SingleAsync(quote => quote.Id == created.Id));
        Assert.Equal("Updated Author", stored.Author);
        Assert.Equal(created.Text, stored.Text); // text is immutable
    }

    [Fact]
    public async Task UpdateQuote_WithInvalidAuthor_ReturnsValidationProblemAndKeepsAuthor()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;
        var created = await client.CreateQuoteAsync(author: "Original Author");

        var response = await client.PutAsJsonAsync($"/api/quotes/{created.Id}", new { author = "   " });

        await response.AssertValidationProblemAsync("Author");
        var stored = await factory.WithDbContextAsync(db =>
            db.Quotes.AsNoTracking().SingleAsync(quote => quote.Id == created.Id));
        Assert.Equal("Original Author", stored.Author);
    }

    [Fact]
    public async Task UpdateQuote_WithMissingId_ReturnsNotFound()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        var response = await client.PutAsJsonAsync($"/api/quotes/{int.MaxValue}", new { author = "Nobody" });

        await response.AssertProblemAsync(HttpStatusCode.NotFound);
    }

    // ---- DELETE /api/quotes/{id} --------------------------------------------

    [Fact]
    public async Task DeleteQuote_WithValidToken_SoftDeletesQuote()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;
        var created = await client.CreateQuoteAsync();

        var response = await client.DeleteAsync($"/api/quotes/{created.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        // Gone from the API...
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/quotes/{created.Id}")).StatusCode);
        var page = await client.GetFromJsonAsync<QuotePageResponse>("/api/quotes");
        Assert.Equal(0, page!.TotalCount);

        // ...but the row is kept and flagged (soft delete).
        var stored = await factory.WithDbContextAsync(db =>
            db.Quotes.IgnoreQueryFilters().AsNoTracking().SingleAsync(quote => quote.Id == created.Id));
        Assert.True(stored.IsDeleted);

        // A second delete cannot see it any more.
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/quotes/{created.Id}")).StatusCode);
    }

    [Fact]
    public async Task DeleteQuote_WithMissingId_ReturnsNotFound()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        var response = await client.DeleteAsync($"/api/quotes/{int.MaxValue}");

        await response.AssertProblemAsync(HttpStatusCode.NotFound);
    }
    [Fact]
    public async Task UpdateQuoteText_ThroughEfCore_Throws()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        var created = await client.CreateQuoteAsync(
            author: "Original Author",
            text: "Original text");

        await factory.WithDbContextAsync(async db =>
        {
            var quote = await db.Quotes.SingleAsync(item => item.Id == created.Id);

            db.Entry(quote).Property(item => item.Text).CurrentValue = "Changed text";

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => db.SaveChangesAsync());
        });
    }
    [Fact]
    public async Task QuoteRepository_IgnoresSoftDeletedQuotes()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        var created = await client.CreateQuoteAsync();

        var results = await factory.WithDbContextAsync(async db =>
        {
            var repository = new QuoteRepository(
                db,
                factory.Clock,
                NullLogger<QuoteRepository>.Instance);

            var firstDelete = await repository.DeleteAsync(
                created.Id, CancellationToken.None);

            var fetched = await repository.GetByIdAsync(
                created.Id, CancellationToken.None);

            var updated = await repository.UpdateAuthorAsync(
                created.Id, "New Author", CancellationToken.None);

            var secondDelete = await repository.DeleteAsync(
                created.Id, CancellationToken.None);

            return (firstDelete, fetched, updated, secondDelete);
        });

        Assert.True(results.firstDelete);
        Assert.Null(results.fetched);
        Assert.Null(results.updated);
        Assert.False(results.secondDelete);
    }
    [Fact]
    public async Task QuoteRepository_InvalidAuthorUpdate_DoesNotChangeSavedAuthor()
    {
        var factory = _factory!;
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        var created = await client.CreateQuoteAsync(
            author: "Original Author",
            text: "Original text");

        var result = await factory.WithDbContextAsync(async db =>
        {
            var repository = new QuoteRepository(
                db,
                factory.Clock,
                NullLogger<QuoteRepository>.Instance);

            return await repository.UpdateAuthorAsync(
                created.Id,
                new string('A', 201),
                CancellationToken.None);
        });

        Assert.NotNull(result);
        Assert.False(result.IsSuccess);

        var savedAuthor = await factory.WithDbContextAsync(db =>
            db.Quotes
                .Where(item => item.Id == created.Id)
                .Select(item => item.Author)
                .SingleAsync());

        Assert.Equal("Original Author", savedAuthor);
    }
}
