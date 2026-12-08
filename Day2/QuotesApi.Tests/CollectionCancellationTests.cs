
using System.Net.Http.Json;

namespace QuotesApi.Tests;

public class CollectionCancellationTests
    : IClassFixture<CancellationWebApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly CancellationWebApplicationFactory _factory;

    public CollectionCancellationTests(
        CancellationWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task AddQuote_WhenRequestIsCancelled_ShouldStopOperation()
    {
        // Arrange
        using var cancellationTokenSource = new CancellationTokenSource();

        // Act: Start the request
        var requestTask = _client.PostAsJsonAsync(
            "/api/collections/1/items",
            new { quoteId = 42 },
            cancellationTokenSource.Token);

        // Wait until the repository receives the request
        await _factory.BlockingRepository.WaitUntilRequestStartedAsync(
            TimeSpan.FromSeconds(5));

        // Cancel the HTTP request
        cancellationTokenSource.Cancel();

        // Assert: The client request is cancelled
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await requestTask);

        // Assert: Cancellation reaches the repository
        await _factory.BlockingRepository.WaitUntilCancellationObservedAsync(
            TimeSpan.FromSeconds(5));
    }
}
