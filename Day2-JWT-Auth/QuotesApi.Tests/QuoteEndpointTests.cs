using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Repositories;

namespace QuotesApi.Tests;

[Collection("SQL Server collection")]
public class QuoteEndpointTests
    : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private HttpClient _client = null!;
    private readonly CustomWebApplicationFactory _factory;

    public QuoteEndpointTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    // POST and DELETE need a bearer token, so these tests use a logged-in client.
    public async Task InitializeAsync() =>
        _client = await _factory.CreateAuthenticatedClientAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<int> CreateQuoteAsync(string author = "Maya Angelou", string text = "Nothing will work unless you do.")
    {
        var response = await _client.PostAsJsonAsync("/api/quotes", new { author, text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("id").GetInt32();
    }

    private static async Task AssertValidationErrorAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var errors = problem.RootElement.GetProperty("errors");
        Assert.True(
            errors.EnumerateObject().Any(error => error.Name.Equals(field, StringComparison.OrdinalIgnoreCase)),
            $"Expected a validation error for '{field}'.");
    }

    // Creation

    [Fact]
    public async Task CreateQuote_WithValidData_Returns201AndCanBeReadBack()
    {
        var id = await CreateQuoteAsync("  Seneca  ", "Luck is what happens when preparation meets opportunity.");

        // Reading back goes through EF Core's private constructor binding.
        var quote = await _client.GetFromJsonAsync<JsonElement>($"/api/quotes/{id}");

        Assert.Equal("Seneca", quote.GetProperty("author").GetString());
        Assert.Equal(
            "Luck is what happens when preparation meets opportunity.",
            quote.GetProperty("text").GetString());
    }

    [Fact]
    public async Task CreateQuote_WithAuthorLongerThan200Characters_Returns400()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes", new { author = new string('A', 201), text = "Valid text" });

        await AssertValidationErrorAsync(response, "Author");
    }

    [Fact]
    public async Task CreateQuote_WithWhitespaceAuthor_Returns400()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes", new { author = "   ", text = "Valid text" });

        await AssertValidationErrorAsync(response, "Author");
    }

    [Fact]
    public async Task CreateQuote_WithTextLongerThan1000Characters_Returns400()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes", new { author = "Valid author", text = new string('T', 1001) });

        await AssertValidationErrorAsync(response, "Text");
    }

    [Theory]
    [InlineData('\n')]
    [InlineData('\r')]
    [InlineData('\t')]
    public async Task CreateQuote_WithAllowedLineBreakInText_Returns201(char lineBreak)
    {
        var text = $"First{lineBreak}Second";

        var response = await _client.PostAsJsonAsync(
            "/api/quotes",
            new { author = "Valid author", text });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(text, body.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task CreateQuote_WithDisallowedControlCharacter_Returns400()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes",
            new { author = "Valid author", text = "First\u0001Second" });

        await AssertValidationErrorAsync(response, "Text");
    }

    [Fact]
    public async Task CreateQuote_WithControlCharacterInAuthor_Returns400()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes",
            new { author = "First\u0001Second", text = "Valid text" });

        await AssertValidationErrorAsync(response, "Author");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task GetQuotes_WithOutOfRangePageSize_Returns400(int size)
    {
        var response = await _client.GetAsync($"/api/quotes?page=1&size={size}");

        await AssertValidationErrorAsync(response, "size");
    }

    [Fact]
    public async Task GetQuotes_WithNonPositivePage_Returns400()
    {
        var response = await _client.GetAsync("/api/quotes?page=0&size=20");

        await AssertValidationErrorAsync(response, "page");
    }

    // Immutable Text

    [Fact]
    public async Task UpdateQuote_ChangesAuthorButNeverText()
    {
        var id = await CreateQuoteAsync("Old Author", "Original text");

        // A client still sending "text" must not be able to change it.
        var response = await _client.PutAsJsonAsync(
            $"/api/quotes/{id}", new { author = "New Author", text = "Hacked text" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var quote = await _client.GetFromJsonAsync<JsonElement>($"/api/quotes/{id}");
        Assert.Equal("New Author", quote.GetProperty("author").GetString());
        Assert.Equal("Original text", quote.GetProperty("text").GetString());
    }

    [Fact]
    public async Task UpdateQuote_WithInvalidAuthor_Returns400()
    {
        var id = await CreateQuoteAsync();

        var response = await _client.PutAsJsonAsync(
            $"/api/quotes/{id}", new { author = new string('A', 201) });

        await AssertValidationErrorAsync(response, "Author");
    }

    [Fact]
    public async Task ModifyingTextOfSavedQuote_ThroughEfCore_Throws()
    {
        var id = await CreateQuoteAsync("Author", "Original text");

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var quote = await dbContext.Quotes.SingleAsync(item => item.Id == id);
        dbContext.Entry(quote).Property(item => item.Text).CurrentValue = "Changed text";

        await Assert.ThrowsAsync<InvalidOperationException>(() => dbContext.SaveChangesAsync());
    }

    // Soft deletion

    [Fact]
    public async Task DeleteQuote_SoftDeletesAndHidesQuoteFromAllEndpoints()
    {
        var id = await CreateQuoteAsync();

        var deleteResponse = await _client.DeleteAsync($"/api/quotes/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        // Not retrievable, updatable or deletable again.
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/quotes/{id}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await _client.PutAsJsonAsync($"/api/quotes/{id}", new { author = "New Author" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"/api/quotes/{id}")).StatusCode);

        // Not listed.
        var page = await _client.GetFromJsonAsync<JsonElement>("/api/quotes?page=1&size=100");
        Assert.DoesNotContain(
            page.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == id);

        // But the row still exists, flagged as deleted.
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var stored = await dbContext.Quotes.IgnoreQueryFilters().SingleAsync(item => item.Id == id);
        Assert.True(stored.IsDeleted);
    }

    [Fact]
    public async Task Repository_IgnoresSoftDeletedQuotes()
    {
        var id = await CreateQuoteAsync();

        await using var scope = _factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IQuoteRepository>();

        Assert.True(await repository.DeleteAsync(id, CancellationToken.None));

        Assert.Null(await repository.GetByIdAsync(id, CancellationToken.None));
        Assert.Null(await repository.UpdateAuthorAsync(id, "New Author", CancellationToken.None));
        Assert.False(await repository.DeleteAsync(id, CancellationToken.None));
    }

    [Fact]
    public async Task Repository_InvalidAuthorUpdateReturnsFailureWithoutChangingSavedAuthor()
    {
        var id = await CreateQuoteAsync("Original Author", "Original text");

        await using var scope = _factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IQuoteRepository>();

        var result = await repository.UpdateAuthorAsync(
            id,
            new string('A', 201),
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.False(result.IsSuccess);
        Assert.Equal(
            "Original Author",
            (await repository.GetByIdAsync(id, CancellationToken.None))?.Author);
    }
}
