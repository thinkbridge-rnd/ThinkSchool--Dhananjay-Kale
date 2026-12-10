using AuthorizationApi.Tests.Auth;

namespace AuthorizationApi.Tests;

public sealed class AuthorizationPolicyTests(
    AuthorizationApiFactory factory)
    : IClassFixture<AuthorizationApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task EditQuotes_WithRequiredScope_Returns200()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/quotes/edit");
        request.Headers.Add("X-Test-User", "101");
        request.Headers.Add("X-Test-Scope", "quotes.write");

        var response = await _client.SendAsync(request);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task EditQuotes_WithoutRequiredScope_Returns403()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/quotes/edit");
        request.Headers.Add("X-Test-User", "101");
        request.Headers.Add("X-Test-Scope", "quotes.read");

        var response = await _client.SendAsync(request);

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task DeleteCollection_ByOwner_Returns200()
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, "/collections/1");
        request.Headers.Add("X-Test-User", "101");

        var response = await _client.SendAsync(request);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task DeleteCollection_ByDifferentUser_Returns403()
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, "/collections/2");
        request.Headers.Add("X-Test-User", "101");

        var response = await _client.SendAsync(request);

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task DeleteCollection_WithMalformedUserId_Returns403()
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, "/collections/2");
        request.Headers.Add("X-Test-User", "not-an-integer");

        var response = await _client.SendAsync(request);

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task DeleteCollection_WithoutAuthentication_Returns401()
    {
        var response = await _client.DeleteAsync("/collections/1");

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task DeleteCollection_WhenCollectionDoesNotExist_Returns404()
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, "/collections/999");
        request.Headers.Add("X-Test-User", "101");

        var response = await _client.SendAsync(request);

        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }
}