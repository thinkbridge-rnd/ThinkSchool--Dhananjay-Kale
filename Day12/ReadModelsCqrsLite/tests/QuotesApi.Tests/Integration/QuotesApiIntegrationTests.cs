using System.Net;
using System.Net.Http.Json;

namespace QuotesApi.Tests.Integration;

public class QuotesApiIntegrationTests
    : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public QuotesApiIntegrationTests(
        CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task CreateAuthor_WithValidName_ReturnsCreated()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/authors",
            new { Name = "Robert C. Martin" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<AuthorResponse>();

        Assert.NotNull(result);
        Assert.True(result.Id > 0);
        Assert.Equal("Robert C. Martin", result.Name);
    }

    [Fact]
    public async Task CreateAuthor_WithEmptyName_ReturnsBadRequest()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/authors",
            new { Name = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateQuote_WithValidData_ReturnsCreated()
    {
        var authorResponse = await _client.PostAsJsonAsync(
            "/api/authors",
            new { Name = "Clean Code Author" });

        var author = await authorResponse.Content
            .ReadFromJsonAsync<AuthorResponse>();

        Assert.NotNull(author);

        var quoteResponse = await _client.PostAsJsonAsync(
            "/api/quotes",
            new
            {
                Text = "Clean code is simple and direct.",
                AuthorId = author.Id
            });

        Assert.Equal(HttpStatusCode.Created, quoteResponse.StatusCode);

        var quote = await quoteResponse.Content
            .ReadFromJsonAsync<QuoteResponse>();

        Assert.NotNull(quote);
        Assert.True(quote.Id > 0);
        Assert.Equal(author.Id, quote.AuthorId);
    }

    [Fact]
    public async Task CreateQuote_WithInvalidAuthorId_ReturnsBadRequest()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes",
            new
            {
                Text = "This quote has no valid author.",
                AuthorId = 999
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetQuoteById_WithExistingQuote_ReturnsOk()
    {
        var authorResponse = await _client.PostAsJsonAsync(
            "/api/authors",
            new { Name = "Test Author" });

        var author = await authorResponse.Content
            .ReadFromJsonAsync<AuthorResponse>();

        Assert.NotNull(author);

        var quoteResponse = await _client.PostAsJsonAsync(
            "/api/quotes",
            new
            {
                Text = "Testing the quote endpoint.",
                AuthorId = author.Id
            });

        var createdQuote = await quoteResponse.Content
            .ReadFromJsonAsync<QuoteResponse>();

        Assert.NotNull(createdQuote);

        var response = await _client.GetAsync(
            $"/api/quotes/{createdQuote.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var quote = await response.Content
            .ReadFromJsonAsync<QuoteDetailsResponse>();

        Assert.NotNull(quote);
        Assert.Equal("Testing the quote endpoint.", quote.Text);
        Assert.Equal("Test Author", quote.AuthorName);
    }

    [Fact]
    public async Task GetQuoteById_WithMissingId_ReturnsNotFound()
    {
        var response = await _client.GetAsync("/api/quotes/999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetAuthorSummary_WithExistingAuthor_ReturnsOk()
    {
        var authorResponse = await _client.PostAsJsonAsync(
            "/api/authors",
            new { Name = "Summary Author" });

        var author = await authorResponse.Content
            .ReadFromJsonAsync<AuthorResponse>();

        Assert.NotNull(author);

        await _client.PostAsJsonAsync(
            "/api/quotes",
            new
            {
                Text = "First quote.",
                AuthorId = author.Id
            });

        await _client.PostAsJsonAsync(
            "/api/quotes",
            new
            {
                Text = "Second quote.",
                AuthorId = author.Id
            });

        var response = await _client.GetAsync(
            $"/api/authors/{author.Id}/summary");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var summary = await response.Content
            .ReadFromJsonAsync<AuthorSummaryResponse>();

        Assert.NotNull(summary);
        Assert.Equal(2, summary.QuoteCount);
        Assert.Equal("Second quote.", summary.MostRecentQuote);
    }

    [Fact]
    public async Task GetAuthorSummary_WithMissingAuthor_ReturnsNotFound()
    {
        var response = await _client.GetAsync(
            "/api/authors/999/summary");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private record AuthorResponse(int Id, string Name);

    private record QuoteResponse(int Id, string Text, int AuthorId);

    private record QuoteDetailsResponse(
        int Id,
        string Text,
        int AuthorId,
        string AuthorName,
        DateTime CreatedAtUtc);

    private record AuthorSummaryResponse(
        int Id,
        string Name,
        int QuoteCount,
        string? MostRecentQuote,
        DateTime? MostRecentQuoteCreatedAtUtc);
}