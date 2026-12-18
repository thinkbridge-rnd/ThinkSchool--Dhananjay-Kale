using System.Net;

namespace QuotesApi.Tests;

/// <summary>
/// End-to-end cancellation tests against the real repository and real EF Core/SQLite.
/// Unlike <see cref="CollectionCancellationTests"/>, which stops at a fake repository,
/// these prove the request-abort token reaches the EF Core command pipeline.
/// </summary>
public class QuoteEfCoreCancellationTests
    : IClassFixture<EfCoreCancellationWebApplicationFactory>
{
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(5);

    // Matches the SQL EF Core generates for GET /api/quotes, and nothing run at startup
    // (e.g. the __EFMigrationsHistory query).
    private const string QuotesTableMarker = "FROM \"Quotes\"";

    private readonly EfCoreCancellationWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public QuoteEfCoreCancellationTests(EfCoreCancellationWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task GetQuotes_WhenRequestIsCancelled_CancellationReachesEfCoreCommand()
    {
        // Arrange
        using var probe = _factory.ReaderInterceptor.Arm(QuotesTableMarker);
        using var cancellationTokenSource = new CancellationTokenSource();

        // Act: start the request; the interceptor holds its first Quotes query.
        var requestTask = _client.GetAsync(
            "/api/quotes?page=1&size=10",
            cancellationTokenSource.Token);

        var tokenCanBeCanceled = await probe.WaitUntilCommandStartedAsync(SignalTimeout);

        // EF Core must have received a real token, not CancellationToken.None.
        Assert.True(
            tokenCanBeCanceled,
            "EF Core received a non-cancellable token; it was not propagated from the request.");
        Assert.Contains(QuotesTableMarker, probe.InterceptedCommandText);

        cancellationTokenSource.Cancel();

        // Assert: the client request is cancelled...
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await requestTask);

        // ...and the cancellation reached the EF Core command via the real repository.
        await probe.WaitUntilCancellationObservedAsync(SignalTimeout);
    }

    [Fact]
    public async Task GetQuotes_AfterCancelledRequest_SubsequentRequestSucceeds()
    {
        // A cancelled request must not leave the shared host, the SQLite database or the
        // interceptor in a bad state for later requests.
        using (var probe = _factory.ReaderInterceptor.Arm(QuotesTableMarker))
        using (var cancellationTokenSource = new CancellationTokenSource())
        {
            var cancelledRequest = _client.GetAsync(
                "/api/quotes",
                cancellationTokenSource.Token);

            await probe.WaitUntilCommandStartedAsync(SignalTimeout);
            cancellationTokenSource.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await cancelledRequest);
            await probe.WaitUntilCancellationObservedAsync(SignalTimeout);
        }

        // Interceptor is disarmed: this request goes straight through to SQLite.
        var response = await _client.GetAsync("/api/quotes");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
