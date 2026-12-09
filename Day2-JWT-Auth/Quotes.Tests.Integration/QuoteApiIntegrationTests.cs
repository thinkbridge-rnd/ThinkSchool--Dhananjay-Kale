using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;

namespace Quotes.Tests.Integration;

public class QuoteApiIntegrationTests
{
    private static async Task<HttpClient> CreateAuthenticatedClientAsync(
        IntegrationWebApplicationFactory factory)
    {
        var client = factory.CreateClient();

        var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new
            {
                email = IntegrationWebApplicationFactory.TestEmail,
                password = IntegrationWebApplicationFactory.TestPassword
            });

        loginResponse.EnsureSuccessStatusCode();

        using var json = JsonDocument.Parse(
            await loginResponse.Content.ReadAsStringAsync());

        var token = json.RootElement
            .GetProperty("access_token")
            .GetString()!;

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    private static async Task<int> CreateQuoteAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/quotes", new
        {
            author = "Integration Author",
            text = "Integration testing verifies the complete application."
        });

        response.EnsureSuccessStatusCode();

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        return json.RootElement.GetProperty("id").GetInt32();
    }

    // Original test 1 - preserved
    [Fact]
    public async Task CreateQuote_WithValidData_Returns201Created()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);

        var response = await client.PostAsJsonAsync(
            "/api/quotes",
            new
            {
                author = "Integration Test Author",
                text = "Integration testing verifies the complete application."
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.True(json.RootElement.GetProperty("id").GetInt32() > 0);
    }

    // Original test 2 - preserved
    [Fact]
    public async Task CreateQuote_WithInvalidAuthor_Returns400ProblemDetails()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);

        var response = await client.PostAsJsonAsync(
            "/api/quotes",
            new
            {
                author = "   ",
                text = "This request should fail validation."
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.True(json.RootElement.TryGetProperty("errors", out var errors));
        Assert.NotEmpty(errors.EnumerateObject());
    }

    [Fact]
    public async Task DatabaseStartup_AppliesEfCoreMigrations()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        await using var scope = factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        var migrations = await db.Database.GetAppliedMigrationsAsync();

        Assert.NotEmpty(migrations);
    }

    [Fact]
    public async Task GetQuotes_WithoutToken_Returns200()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/quotes");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetQuotes_WithInvalidPage_Returns400()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/quotes?page=0");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task CreateQuote_WithoutToken_Returns401()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/quotes", new
        {
            author = "Test",
            text = "Unauthorized request"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetQuoteById_WithExistingQuote_Returns200()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);

        var id = await CreateQuoteAsync(client);

        var response = await client.GetAsync($"/api/quotes/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetQuoteById_WithMissingId_Returns404()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/quotes/999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateQuote_WithoutToken_Returns401()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PutAsJsonAsync("/api/quotes/1", new
        {
            author = "Updated Author"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task UpdateQuote_WithValidToken_ChangesAuthor()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);

        var id = await CreateQuoteAsync(client);

        var response = await client.PutAsJsonAsync($"/api/quotes/{id}", new
        {
            author = "Updated Author"
        });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var getResponse = await client.GetAsync($"/api/quotes/{id}");

        using var json = JsonDocument.Parse(
            await getResponse.Content.ReadAsStringAsync());

        Assert.Equal("Updated Author",
            json.RootElement.GetProperty("author").GetString());
    }

    [Fact]
    public async Task DeleteQuote_WithoutToken_Returns401()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.DeleteAsync("/api/quotes/1");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task DeleteQuote_WithValidToken_SoftDeletesQuote()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);

        var id = await CreateQuoteAsync(client);

        var deleteResponse = await client.DeleteAsync($"/api/quotes/{id}");

        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var getResponse = await client.GetAsync($"/api/quotes/{id}");

        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);
    }

    [Fact]
    public async Task CreateCollection_WithoutToken_Returns401()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/collections", new
        {
            name = "Unauthorized Collection"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateCollection_WithValidToken_Returns201()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);

        var response = await client.PostAsJsonAsync("/api/collections", new
        {
            name = "My Favorites"
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.True(json.RootElement.GetProperty("id").GetInt32() > 0);
    }

    [Fact]
    public async Task AddItem_UsesFakeClockTimestamp()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);

        var createResponse = await client.PostAsJsonAsync("/api/collections", new
        {
            name = "Clock Test"
        });

        createResponse.EnsureSuccessStatusCode();

        using var created = JsonDocument.Parse(
            await createResponse.Content.ReadAsStringAsync());

        var collectionId = created.RootElement
            .GetProperty("id")
            .GetInt32();

        var addResponse = await client.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items",
            new { quoteId = 42 });

        Assert.Equal(HttpStatusCode.OK, addResponse.StatusCode);

        using var result = JsonDocument.Parse(
            await addResponse.Content.ReadAsStringAsync());

        var addedAt = result.RootElement
            .GetProperty("items")[0]
            .GetProperty("addedAt")
            .GetDateTimeOffset();

        Assert.Equal(factory.Clock.UtcNow, addedAt);
    }
}
