using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace QuotesApi.Tests;

public class QuoteEndpointTests
    : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public QuoteEndpointTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task CreateQuote_WithInvalidInput_ReturnsBadRequest()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes",
            new { author = "Ada Lovelace", text = " " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var problemBody = await response.Content.ReadAsStringAsync();
        using var problem = JsonDocument.Parse(problemBody);
        Assert.True(problem.RootElement.TryGetProperty("errors", out var errors), problemBody);
        Assert.True(errors.TryGetProperty("text", out var textErrors), problemBody);
        Assert.Equal(
            "Text is required.",
            textErrors[0]
                .GetString());
    }

    [Fact]
    public async Task DeleteQuote_SoftDeletesAndHidesQuoteFromReads()
    {
        var createResponse = await _client.PostAsJsonAsync(
            "/api/quotes",
            new { author = "Ada Lovelace", text = "A thoughtful quote." });

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        using var document = JsonDocument.Parse(
            await createResponse.Content.ReadAsStringAsync());
        var quoteId = document.RootElement.GetProperty("id").GetInt32();

        var deleteResponse = await _client.DeleteAsync($"/api/quotes/{quoteId}");

        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var getResponse = await _client.GetAsync($"/api/quotes/{quoteId}");
        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);

        var listResponse = await _client.GetAsync("/api/quotes");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        using var listDocument = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync());
        Assert.DoesNotContain(
            listDocument.RootElement.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == quoteId);
    }
}
