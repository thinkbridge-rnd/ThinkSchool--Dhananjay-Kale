
using System.Net.Http.Json;

namespace QuotesApi.Tests;

[Collection("SQL Server collection")]
public class CancellationEndpointTests(MsSqlContainerFixture sqlServer)
{
    [Fact]
    public async Task CreateCollection_WhenCancelled_CancelsAddOperation()
    {
        using var factory = new CancellationWebApplicationFactory(
            sqlServer,
            CancellationPoint.Add);

        using var client = factory.CreateClient();

            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue(
                    "Bearer",
                    AuthTestHelpers.CreateTokenWithScopes("collections.write"));
    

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
            sqlServer,
            CancellationPoint.GetById);

        using var client = factory.CreateClient();

        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer",
                AuthTestHelpers.CreateTokenWithScopes("collections.write"));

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
            sqlServer,
            CancellationPoint.Update);

        using var client = factory.CreateClient();

        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer",
                AuthTestHelpers.CreateTokenWithScopes("collections.write"));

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
            sqlServer,
            CancellationPoint.GetById);

        using var client = factory.CreateClient();

        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer",
                AuthTestHelpers.CreateTokenWithScopes("collections.write"));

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
            sqlServer,
            CancellationPoint.Update);

        using var client = factory.CreateClient();

        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer",
                AuthTestHelpers.CreateTokenWithScopes("collections.write"));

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

        var completedTask = await Task.WhenAny(
                repository.RequestStarted.Task,
                requestTask,
                Task.Delay(TimeSpan.FromSeconds(5)));

            if (completedTask == requestTask)
            {
                using var response = await requestTask;
                var body = await response.Content.ReadAsStringAsync();

                Assert.Fail(
                    $"Request completed before UpdateAsync was reached. " +
                    $"Status: {(int)response.StatusCode} {response.StatusCode}. " +
                    $"Body: {body}");
            }

            if (completedTask != repository.RequestStarted.Task)
            {
                Assert.Fail(
                    "Request did not reach the repository cancellation point within 5 seconds.");
            }

        cancellationTokenSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await requestTask);

        await repository.CancellationObserved.Task.WaitAsync(
            TimeSpan.FromSeconds(5));
    }
}
