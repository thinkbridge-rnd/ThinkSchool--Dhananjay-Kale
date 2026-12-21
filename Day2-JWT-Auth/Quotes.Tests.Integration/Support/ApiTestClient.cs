using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Http;
using QuotesApi.Contracts;

namespace Quotes.Tests.Integration.Support;

/// <summary>
/// Thin helpers over HttpClient. Every call goes through the real HTTP
/// pipeline; bodies are read into the production contract records.
/// </summary>
public static class ApiTestClient
{
    public const string ProblemJson = "application/problem+json";

    /// <summary>Signs in through the real login endpoint and returns the token pair.</summary>
    public static async Task<LoginResponse> LoginAsync(
        this HttpClient client,
        string email = IntegrationWebApplicationFactory.TestEmail,
        string password = IntegrationWebApplicationFactory.TestPassword)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    /// <summary>New client for the factory, signed in as the given user (seeded user by default).</summary>
    public static async Task<(HttpClient Client, LoginResponse Tokens)> CreateAuthenticatedClientAsync(
        this IntegrationWebApplicationFactory factory,
        string email = IntegrationWebApplicationFactory.TestEmail,
        string password = IntegrationWebApplicationFactory.TestPassword)
    {
        var client = factory.CreateClient();
        var tokens = await client.LoginAsync(email, password);
        client.UseBearer(tokens.AccessToken);
        return (client, tokens);
    }

    public static HttpClient UseBearer(this HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static Task<HttpResponseMessage> RefreshAsync(this HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });

    public static Task<HttpResponseMessage> LogoutAsync(this HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/logout", new { refreshToken });

    public static async Task<QuoteResponse> CreateQuoteAsync(
        this HttpClient client,
        string author = "Integration Author",
        string text = "Integration testing verifies the complete application.")
    {
        var response = await client.PostAsJsonAsync("/api/quotes", new { author, text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<QuoteResponse>())!;
    }

    public static async Task<CollectionResponse> CreateCollectionAsync(
        this HttpClient client,
        string name = "Favourites")
    {
        var response = await client.PostAsJsonAsync("/api/collections", new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CollectionResponse>())!;
    }

    public static Task<HttpResponseMessage> AddCollectionItemAsync(
        this HttpClient client, int collectionId, int quoteId) =>
        client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });

    public static Task<HttpResponseMessage> RemoveCollectionItemAsync(
        this HttpClient client, int collectionId, int quoteId) =>
        client.DeleteAsync($"/api/collections/{collectionId}/items/{quoteId}");

    /// <summary>Sends a raw JSON string (for malformed or incomplete bodies).</summary>
    public static Task<HttpResponseMessage> PostRawJsonAsync(
        this HttpClient client, string url, string json) =>
        client.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));

    /// <summary>
    /// Asserts an application/problem+json response with the given status and
    /// returns it. Only the status, media type and the app's own fields are
    /// asserted by callers, never framework-generated message text.
    /// </summary>
    public static async Task<HttpValidationProblemDetails> AssertProblemAsync(
        this HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);

        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal((int)expectedStatus, problem.Status);
        return problem;
    }

    /// <summary>Asserts a 400 validation problem whose errors contain exactly the given fields.</summary>
    public static async Task<HttpValidationProblemDetails> AssertValidationProblemAsync(
        this HttpResponseMessage response, params string[] expectedFields)
    {
        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest);
        var keys = problem.Errors.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.True(
            keys.SetEquals(expectedFields),
            $"Expected error fields [{string.Join(", ", expectedFields)}] but got [{string.Join(", ", keys)}].");
        Assert.All(problem.Errors.Values, messages => Assert.NotEmpty(messages));
        return problem;
    }
}
