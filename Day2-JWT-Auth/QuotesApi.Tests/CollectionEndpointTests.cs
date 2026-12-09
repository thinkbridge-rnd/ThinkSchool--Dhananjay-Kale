
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace QuotesApi.Tests;

public class CollectionEndpointTests
    : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly CustomWebApplicationFactory _factory;

    public CollectionEndpointTests(
        CustomWebApplicationFactory factory)
    {
        _factory = factory;
        // _client = factory.CreateClient();
    }

    [Fact]
    public async Task AddDuplicateQuote_ShouldReturn400ProblemDetails()
    {
        using var _client = await _factory.CreateAuthenticatedClientAsync();
        // Arrange: Create collection
        var createResponse = await _client.PostAsJsonAsync(
            "/api/collections",
            new
            {
                name = "My Favorites",
                
            });

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var responseBody = await createResponse.Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(responseBody);

        var collectionId = document.RootElement
            .GetProperty("id")
            .GetInt32();

        var endpoint = $"/api/collections/{collectionId}/items";

        var request = new { quoteId = 42 };

        // Act: Add quote first time
        var firstResponse = await _client.PostAsJsonAsync(
            endpoint,
            request);

        // Assert: First addition succeeds
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);

        // Act: Add the same quote again
        var duplicateResponse = await _client.PostAsJsonAsync(
            endpoint,
            request);

        // Assert: Duplicate is rejected
        Assert.Equal(
            HttpStatusCode.BadRequest,
            duplicateResponse.StatusCode);

        Assert.Equal(
            "application/problem+json",
            duplicateResponse.Content.Headers.ContentType?.MediaType);

        var problemBody =
            await duplicateResponse.Content.ReadAsStringAsync();

        using var problem = JsonDocument.Parse(problemBody);

        Assert.Equal(
            400,
            problem.RootElement.GetProperty("status").GetInt32());

        Assert.Equal(
            "Quote already exists in the collection.",
            problem.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task AddItem_ShouldUseFakeClockTimestamp()
    {
        using var _client = await _factory.CreateAuthenticatedClientAsync();
        // Arrange
        var createResponse = await _client.PostAsJsonAsync(
            "/api/collections",
            new
            {
                name = "My Favorites",
                
            });

        var responseBody = await createResponse.Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(responseBody);

        var collectionId = document.RootElement
            .GetProperty("id")
            .GetInt32();

        // Act
        var addResponse = await _client.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items",
            new { quoteId = 100 });

        // Assert
        Assert.Equal(HttpStatusCode.OK, addResponse.StatusCode);

        var result = await addResponse.Content.ReadAsStringAsync();

        using var resultDocument = JsonDocument.Parse(result);

        var addedAt = resultDocument.RootElement
            .GetProperty("items")[0]
            .GetProperty("addedAt")
            .GetDateTimeOffset();

        Assert.Equal(_factory.Clock.UtcNow, addedAt);
    }

    [Fact]
    public async Task AddItem_WhenRequestIsCancelled_CancelsRepositoryOperation()
    {
        await using var factory = new CancellationWebApplicationFactory(CancellationPoint.GetById);
        using var client = await factory.CreateAuthenticatedClientAsync();
        using var cancellationTokenSource = new CancellationTokenSource();

        var requestTask = client.PostAsJsonAsync(
            "/api/collections/1/items",
            new { QuoteId = 123 },
            cancellationTokenSource.Token);

        await factory.Repository.RequestStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        cancellationTokenSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await requestTask);

        await factory.Repository.CancellationObserved.Task.WaitAsync(
            TimeSpan.FromSeconds(5));
    }

}
