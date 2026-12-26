
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Auth;

namespace QuotesApi.Tests;

[Collection("SQL Server collection")]
public class CollectionEndpointTests
    : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly CustomWebApplicationFactory _factory;
    private readonly MsSqlContainerFixture _sqlServer;

    public CollectionEndpointTests(
        CustomWebApplicationFactory factory,
        MsSqlContainerFixture sqlServer)
    {
        _factory = factory;
        _sqlServer = sqlServer;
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
        await using var factory = new CancellationWebApplicationFactory(
            _sqlServer, CancellationPoint.GetById);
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

    [Theory]
    [InlineData("not-an-integer")]
    [InlineData("0")]
    public async Task CreateCollection_WithInvalidSubject_Returns403(string subject)
    {
        using var client = CreateAuthenticatedClient(subject);

        var response = await client.PostAsJsonAsync(
            "/api/collections",
            new { name = "Invalid Owner" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AddOrRemoveItem_WhenCollectionDoesNotExist_Returns404()
    {
        using var client = await _factory.CreateAuthenticatedClientAsync();

        var addResponse = await client.PostAsJsonAsync(
            "/api/collections/999/items",
            new { quoteId = 42 });
        var removeResponse = await client.DeleteAsync(
            "/api/collections/999/items/42");

        Assert.Equal(HttpStatusCode.NotFound, addResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, removeResponse.StatusCode);
    }

    [Fact]
    public async Task AddOrRemoveItem_ByDifferentUser_Returns403()
    {
        using var ownerClient = await _factory.CreateAuthenticatedClientAsync();

        var collectionId = await CreateCollectionAsync(ownerClient);

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        var ownerId = await dbContext.Collections
            .Where(collection => collection.Id == collectionId)
            .Select(collection => collection.OwnerId)
            .SingleAsync();

        var differentUserId = ownerId == int.MaxValue
            ? ownerId - 1
            : ownerId + 1;

        using var otherUserClient = CreateAuthenticatedClient(
            differentUserId.ToString());

        var addResponse = await otherUserClient.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items",
            new { quoteId = 42 });

        var removeResponse = await otherUserClient.DeleteAsync(
            $"/api/collections/{collectionId}/items/42");

        Assert.Equal(HttpStatusCode.Forbidden, addResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, removeResponse.StatusCode);
    }
    [Fact]
    public async Task RemoveItem_ByOwner_Returns204AndRemovesItem()
    {
        using var client = await _factory.CreateAuthenticatedClientAsync();
        var collectionId = await CreateCollectionAsync(client);
        var addResponse = await client.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items",
            new { quoteId = 42 });
        Assert.Equal(HttpStatusCode.OK, addResponse.StatusCode);

        var removeResponse = await client.DeleteAsync(
            $"/api/collections/{collectionId}/items/42");

        Assert.Equal(HttpStatusCode.NoContent, removeResponse.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var collection = await dbContext.Collections
            .SingleAsync(item => item.Id == collectionId);
        Assert.Empty(collection.Items);
    }

    private HttpClient CreateAuthenticatedClient(string subject)
    {
        var client = _factory.CreateClient();
        var token = AuthTestHelpers.CreateTokenWithSubject(
            subject,
            ApiPolicies.CollectionsWriteScope);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<int> CreateCollectionAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/collections",
            new { name = "My Favorites" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("id").GetInt32();
    }
}
