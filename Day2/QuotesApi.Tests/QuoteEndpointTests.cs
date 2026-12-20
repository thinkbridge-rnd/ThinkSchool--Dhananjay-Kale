using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;

namespace QuotesApi.Tests;

public class QuoteEndpointTests
    : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public QuoteEndpointTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task CreateQuote_WithValidInput_ReturnsCreatedQuoteWithLocation()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes",
            new { author = "Ada Lovelace", text = "A thoughtful quote." });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var quoteId = document.RootElement.GetProperty("id").GetInt32();
        Assert.True(quoteId > 0);
        Assert.Equal("Ada Lovelace", document.RootElement.GetProperty("author").GetString());
        Assert.Equal("A thoughtful quote.", document.RootElement.GetProperty("text").GetString());
        Assert.Equal($"/api/quotes/{quoteId}", response.Headers.Location?.OriginalString);

        var getResponse = await _client.GetAsync($"/api/quotes/{quoteId}");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
    }

    [Fact]
    public async Task CreateQuote_WithInvalidInput_ReturnsBadRequest()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes",
            new { author = "Ada Lovelace", text = " " });

        await AssertDomainValidationProblemAsync(response, "text", "Text is required.");
    }

    [Fact]
    public async Task CreateQuote_WithMissingAuthor_ReturnsDomainAuthorError()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes",
            new { text = "A thoughtful quote." });

        await AssertDomainValidationProblemAsync(response, "author", "Author is required.");
    }

    [Fact]
    public async Task CreateQuote_WithAuthorOver200Characters_ReturnsDomainAuthorError()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes",
            new { author = new string('a', 201), text = "A thoughtful quote." });

        await AssertDomainValidationProblemAsync(
            response, "author", "Author cannot exceed 200 characters.");
    }

    [Fact]
    public async Task CreateQuote_WithTextOver1000Characters_ReturnsDomainTextError()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes",
            new { author = "Ada Lovelace", text = new string('a', 1001) });

        await AssertDomainValidationProblemAsync(
            response, "text", "Text cannot exceed 1000 characters.");
    }

    [Fact]
    public async Task CreateQuote_WithInvalidInput_DoesNotPersistAnything()
    {
        var before = await CountAllQuoteRowsAsync();

        var response = await _client.PostAsJsonAsync(
            "/api/quotes",
            new { author = " ", text = "A thoughtful quote." });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, await CountAllQuoteRowsAsync());
    }

    [Fact]
    public async Task UpdateQuote_ChangesAuthorButNeverText()
    {
        var quoteId = await CreateQuoteAsync("Ada Lovelace", "Original text.");

        // The body also carries "text": the API must ignore it, because Text is immutable.
        var putResponse = await _client.PutAsJsonAsync(
            $"/api/quotes/{quoteId}",
            new { author = "Grace Hopper", text = "Tampered text." });

        Assert.Equal(HttpStatusCode.NoContent, putResponse.StatusCode);

        using var document = JsonDocument.Parse(
            await _client.GetStringAsync($"/api/quotes/{quoteId}"));
        Assert.Equal("Grace Hopper", document.RootElement.GetProperty("author").GetString());
        Assert.Equal("Original text.", document.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task UpdateQuote_WithInvalidAuthor_ReturnsDomainErrorAndKeepsAuthor()
    {
        var quoteId = await CreateQuoteAsync("Ada Lovelace", "Original text.");

        var putResponse = await _client.PutAsJsonAsync(
            $"/api/quotes/{quoteId}",
            new { author = new string('a', 201) });

        await AssertDomainValidationProblemAsync(
            putResponse, "author", "Author cannot exceed 200 characters.");

        using var document = JsonDocument.Parse(
            await _client.GetStringAsync($"/api/quotes/{quoteId}"));
        Assert.Equal("Ada Lovelace", document.RootElement.GetProperty("author").GetString());
    }

    [Fact]
    public async Task DeleteQuote_SoftDeletesAndHidesQuoteFromReads()
    {
        var quoteId = await CreateQuoteAsync("Ada Lovelace", "A thoughtful quote.");

        var deleteResponse = await _client.DeleteAsync($"/api/quotes/{quoteId}");

        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var getResponse = await _client.GetAsync($"/api/quotes/{quoteId}");
        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);

        var listResponse = await _client.GetAsync("/api/quotes?size=100");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        using var listDocument = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync());
        Assert.DoesNotContain(
            listDocument.RootElement.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == quoteId);
    }

    [Fact]
    public async Task DeleteQuote_KeepsRowInDatabaseWithIsDeletedFlag()
    {
        var quoteId = await CreateQuoteAsync("Ada Lovelace", "Keep me for audit.");

        var deleteResponse = await _client.DeleteAsync($"/api/quotes/{quoteId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var row = await dbContext.Quotes.AsNoTracking().SingleOrDefaultAsync(q => q.Id == quoteId);

        Assert.NotNull(row);
        Assert.True(row.IsDeleted);
        Assert.Equal("Keep me for audit.", row.Text);
    }

    [Fact]
    public async Task DeleteQuote_Twice_SecondCallReturnsNotFound()
    {
        var quoteId = await CreateQuoteAsync("Ada Lovelace", "A thoughtful quote.");

        var first = await _client.DeleteAsync($"/api/quotes/{quoteId}");
        var second = await _client.DeleteAsync($"/api/quotes/{quoteId}");

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
    }

    [Fact]
    public async Task UpdateQuote_AfterDelete_ReturnsNotFound()
    {
        var quoteId = await CreateQuoteAsync("Ada Lovelace", "A thoughtful quote.");
        await _client.DeleteAsync($"/api/quotes/{quoteId}");

        var putResponse = await _client.PutAsJsonAsync(
            $"/api/quotes/{quoteId}",
            new { author = "Grace Hopper" });

        Assert.Equal(HttpStatusCode.NotFound, putResponse.StatusCode);
    }

    private async Task<int> CreateQuoteAsync(string author, string text)
    {
        var response = await _client.PostAsJsonAsync("/api/quotes", new { author, text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("id").GetInt32();
    }

    private async Task<int> CountAllQuoteRowsAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await dbContext.Quotes.CountAsync();
    }

    private static async Task AssertDomainValidationProblemAsync(
        HttpResponseMessage response, string field, string expectedMessage)
    {
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var problem = JsonDocument.Parse(body);
        Assert.True(problem.RootElement.TryGetProperty("errors", out var errors), body);
        Assert.True(errors.TryGetProperty(field, out var fieldErrors), body);
        Assert.Equal(expectedMessage, fieldErrors[0].GetString());
    }
}
