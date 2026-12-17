using System.Net;
using System.Net.Http.Json;
using System.Text;
using CollectionsApi.Contracts;
using CollectionsApi.Domain;
using CollectionsApi.Repositories;
using CollectionsApi.Tests.Support;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace CollectionsApi.Tests.Api;

public sealed class CollectionEndpointTests(CollectionsApiFactory factory)
    : IClassFixture<CollectionsApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<CollectionResponse> CreateCollectionAsync()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/collections", new CreateCollectionRequest("Favourites", 7));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CollectionResponse>())!;
    }

    private Task<HttpResponseMessage> AddQuoteAsync(int collectionId, int quoteId) =>
        _client.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items", new AddCollectionItemRequest(quoteId));

    private static async Task<ProblemDetails> AssertProblemAsync(
        HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal((int)expectedStatus, problem.Status);
        Assert.False(string.IsNullOrWhiteSpace(problem.Title));
        Assert.False(string.IsNullOrWhiteSpace(problem.Detail));
        return problem;
    }

    [Fact]
    public async Task Create_WithValidData_Returns201()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/collections", new CreateCollectionRequest("Favourites", 7));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CollectionResponse>();
        Assert.True(body!.Id > 0);
        Assert.Equal("Favourites", body.Name);
        Assert.Equal(7, body.OwnerId);
        Assert.Empty(body.Items);
        Assert.Equal($"/api/collections/{body.Id}", response.Headers.Location?.ToString());
    }

    [Theory]
    [InlineData("{\"name\":\"ab\",\"ownerId\":7}")]
    [InlineData("{\"ownerId\":7}")]
    [InlineData("{not json")]
    public async Task Create_WithInvalidBody_Returns400Problem(string json)
    {
        var response = await _client.PostAsync(
            "/api/collections", new StringContent(json, Encoding.UTF8, "application/json"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AddQuote_Returns200AndPersistsItem()
    {
        var collection = await CreateCollectionAsync();

        var response = await AddQuoteAsync(collection.Id, 42);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CollectionResponse>();
        Assert.Equal(
            new CollectionItemResponse(42, CollectionsApiFactory.Now), Assert.Single(body!.Items));
        Assert.Equal(42, Assert.Single(await factory.GetStoredQuoteIdsAsync(collection.Id)));
    }

    [Fact]
    public async Task RemoveQuote_Returns204AndDeletesItem()
    {
        var collection = await CreateCollectionAsync();
        await AddQuoteAsync(collection.Id, 42);

        var response = await _client.DeleteAsync($"/api/collections/{collection.Id}/items/42");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await factory.GetStoredQuoteIdsAsync(collection.Id));
    }

    [Fact]
    public async Task RemoveQuote_NotInCollection_Returns404Problem()
    {
        var collection = await CreateCollectionAsync();

        var response = await _client.DeleteAsync($"/api/collections/{collection.Id}/items/42");

        var problem = await AssertProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Quote 42 is not in the collection.", problem.Detail);
    }

    [Fact]
    public async Task UnknownCollection_Returns404Problem()
    {
        await AssertProblemAsync(await AddQuoteAsync(999_999, 42), HttpStatusCode.NotFound);
        await AssertProblemAsync(
            await _client.DeleteAsync("/api/collections/999999/items/42"),
            HttpStatusCode.NotFound);
        await AssertProblemAsync(
            await _client.GetAsync("/api/collections/999999"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Get_FollowingLocationHeader_ReturnsCollectionWithItems()
    {
        var created = await _client.PostAsJsonAsync(
            "/api/collections", new CreateCollectionRequest("Favourites", 7));
        var id = (await created.Content.ReadFromJsonAsync<CollectionResponse>())!.Id;
        await AddQuoteAsync(id, 42);

        var response = await _client.GetAsync(created.Headers.Location);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CollectionResponse>();
        Assert.Equal("Favourites", body!.Name);
        Assert.Equal(
            new CollectionItemResponse(42, CollectionsApiFactory.Now), Assert.Single(body.Items));
    }

    [Fact]
    public async Task AddQuote_Duplicate_Returns400Problem()
    {
        var collection = await CreateCollectionAsync();
        await AddQuoteAsync(collection.Id, 42);

        var response = await AddQuoteAsync(collection.Id, 42);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("Collection rule violated.", problem.Title);
        Assert.Equal("Quote 42 already exists in the collection.", problem.Detail);
        Assert.Equal(42, Assert.Single(await factory.GetStoredQuoteIdsAsync(collection.Id)));
    }

    [Fact]
    public async Task AddQuote_BeyondFiftyItems_Returns400Problem()
    {
        var collection = await CreateCollectionAsync();

        for (var quoteId = 1; quoteId <= 50; quoteId++)
            Assert.Equal(
                HttpStatusCode.OK, (await AddQuoteAsync(collection.Id, quoteId)).StatusCode);

        var response = await AddQuoteAsync(collection.Id, 51);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("A collection cannot contain more than 50 items.", problem.Detail);
        Assert.Equal(50, (await factory.GetStoredQuoteIdsAsync(collection.Id)).Length);
    }

    /// <summary>
    /// Shows DI at work: registering another ICollectionRepository changes what the unmodified
    /// endpoint receives. The failure is an InvalidOperationException that is not a business
    /// rule, so it must be a 500 that reveals nothing.
    /// </summary>
    [Fact]
    public async Task UnexpectedException_FromSubstitutedRepository_Returns500WithoutDetails()
    {
        using var failingFactory = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddScoped<ICollectionRepository, FailingCollectionRepository>()));

        var response = await failingFactory.CreateClient().PostAsJsonAsync(
            "/api/collections", new CreateCollectionRequest("Favourites", 7));

        await AssertProblemAsync(response, HttpStatusCode.InternalServerError);
        Assert.DoesNotContain(
            FailingCollectionRepository.Secret, await response.Content.ReadAsStringAsync());
    }

    private sealed class FailingCollectionRepository : ICollectionRepository
    {
        public const string Secret = "secret-connection-string";

        public Task<Collection?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(Secret);

        public Task AddAsync(Collection collection, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(Secret);

        public Task UpdateAsync(Collection collection, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(Secret);

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(Secret);
    }
}
