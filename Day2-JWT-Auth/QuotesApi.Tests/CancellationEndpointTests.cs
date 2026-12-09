
using System.Net.Http.Json;

namespace QuotesApi.Tests;

public class CancellationEndpointTests
{
    [Fact]
    public async Task CreateCollection_WhenCancelled_CancelsAddOperation()
    {
        using var factory = new CancellationWebApplicationFactory(
            CancellationPoint.Add);

        using var client = await factory.CreateAuthenticatedClientAsync();
    

        await AssertCancellationAsync(
            factory.Repository,
            token => client.PostAsJsonAsync(
                "/api/collections",
                new { Name = "Test Collection" },
                token));
    }

    [Fact]
    public async Task AddItem_WhenLookupIsCancelled_CancelsGetByIdOperation()
    {
        using var factory = new CancellationWebApplicationFactory(
            CancellationPoint.GetById);

        using var client = await factory.CreateAuthenticatedClientAsync();

        await AssertCancellationAsync(
            factory.Repository,
            token => client.PostAsJsonAsync(
                "/api/collections/1/items",
                new { QuoteId = 123 },
                token));
    }

    [Fact]
    public async Task AddItem_WhenUpdateIsCancelled_CancelsUpdateOperation()
    {
        using var factory = new CancellationWebApplicationFactory(
            CancellationPoint.Update);

        using var client = await factory.CreateAuthenticatedClientAsync();

        await AssertCancellationAsync(
            factory.Repository,
            token => client.PostAsJsonAsync(
                "/api/collections/1/items",
                new { QuoteId = 123 },
                token));
    }

    [Fact]
    public async Task DeleteItem_WhenLookupIsCancelled_CancelsGetByIdOperation()
    {
        using var factory = new CancellationWebApplicationFactory(
            CancellationPoint.GetById);

        using var client = await factory.CreateAuthenticatedClientAsync();

        await AssertCancellationAsync(
            factory.Repository,
            token => client.DeleteAsync(
                "/api/collections/1/items/999",
                token));
    }

    [Fact]
    public async Task DeleteItem_WhenUpdateIsCancelled_CancelsUpdateOperation()
    {
        using var factory = new CancellationWebApplicationFactory(
            CancellationPoint.Update);

        using var client = await factory.CreateAuthenticatedClientAsync();

        await AssertCancellationAsync(
            factory.Repository,
            token => client.DeleteAsync(
                "/api/collections/1/items/999",
                token));
    }

    private static async Task AssertCancellationAsync(
        CancellationTestCollectionRepository repository,
        Func<CancellationToken, Task<HttpResponseMessage>> sendRequest)
    {
        using var cancellationTokenSource = new CancellationTokenSource();

        var requestTask = sendRequest(cancellationTokenSource.Token);

        await repository.RequestStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        cancellationTokenSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await requestTask);

        await repository.CancellationObserved.Task.WaitAsync(
            TimeSpan.FromSeconds(5));
    }
}
