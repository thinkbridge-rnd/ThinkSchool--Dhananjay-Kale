using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Auth;
using QuotesApi.Models;


namespace QuotesApi.Tests;

public class AuthEndpointTests
    : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly object ValidQuote = new
    {
        author = "Seneca",
        text = "Luck is what happens when preparation meets opportunity."
    };

    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _anonymousClient;

    public AuthEndpointTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _anonymousClient = factory.CreateClient();
    }

    private async Task<int> CreateQuoteAsAuthenticatedUserAsync()
    {
        var client = await _factory.CreateAuthenticatedClientAsync();
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("id").GetInt32();
    }

    private static void AssertBearerChallenge(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", challenge.Scheme);
    }

    // Login

    [Fact]
    public async Task Login_WithValidCredentials_ReturnsTokens()
    {
        var response = await _anonymousClient.PostAsJsonAsync(
            "/api/auth/login",
            new { email = AuthTestHelpers.TestEmail, password = AuthTestHelpers.TestPassword });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;

        Assert.Equal(3, root.GetProperty("access_token").GetString()!.Split('.').Length);
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("refresh_token").GetString()));
        Assert.Equal(900, root.GetProperty("expires_in").GetInt32());
    }

    [Fact]
    public async Task Login_WithWrongPassword_Returns401()
    {
        var response = await _anonymousClient.PostAsJsonAsync(
            "/api/auth/login",
            new { email = AuthTestHelpers.TestEmail, password = "wrong-password" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_WithUnknownEmail_Returns401()
    {
        var response = await _anonymousClient.PostAsJsonAsync(
            "/api/auth/login",
            new { email = "nobody@example.com", password = AuthTestHelpers.TestPassword });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SeededUser_PasswordIsStoredAsBCryptHash()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await dbContext.Users.SingleAsync(item => item.Email == AuthTestHelpers.TestEmail);

        Assert.NotEqual(AuthTestHelpers.TestPassword, user.PasswordHash);
        Assert.True(BCrypt.Net.BCrypt.Verify(AuthTestHelpers.TestPassword, user.PasswordHash));
    }

    // GET stays public

    [Fact]
    public async Task GetQuotes_WithoutToken_Returns200()
    {
        var id = await CreateQuoteAsAuthenticatedUserAsync();

        Assert.Equal(HttpStatusCode.OK, (await _anonymousClient.GetAsync("/api/quotes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _anonymousClient.GetAsync($"/api/quotes/{id}")).StatusCode);
    }

    // Missing token

    [Fact]
    public async Task CreateQuote_WithoutToken_Returns401WithBearerChallenge()
    {
        var response = await _anonymousClient.PostAsJsonAsync("/api/quotes", ValidQuote);

        AssertBearerChallenge(response);
        // No token sent, so the challenge carries no error.
        Assert.Null(response.Headers.WwwAuthenticate.Single().Parameter);
    }

    [Fact]
    public async Task DeleteQuote_WithoutToken_Returns401WithBearerChallenge()
    {
        var id = await CreateQuoteAsAuthenticatedUserAsync();

        var response = await _anonymousClient.DeleteAsync($"/api/quotes/{id}");

        AssertBearerChallenge(response);
        // The quote must still exist.
        Assert.Equal(HttpStatusCode.OK, (await _anonymousClient.GetAsync($"/api/quotes/{id}")).StatusCode);
    }

    [Fact]
    public async Task UpdateQuote_WithoutToken_Returns401WithBearerChallenge()
    {
        var id = await CreateQuoteAsAuthenticatedUserAsync();

        var response = await _anonymousClient.PutAsJsonAsync(
            $"/api/quotes/{id}", new { author = "Unauthorized Update" });

        AssertBearerChallenge(response);
        var quote = await _anonymousClient.GetFromJsonAsync<JsonElement>($"/api/quotes/{id}");
        Assert.Equal("Seneca", quote.GetProperty("author").GetString());
    }

    // Valid token

    [Fact]
    public async Task CreateQuote_WithValidToken_Returns201()
    {
        var client = await _factory.CreateAuthenticatedClientAsync();

        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
    }

    [Fact]
    public async Task DeleteQuote_WithValidToken_Returns204()
    {
        var id = await CreateQuoteAsAuthenticatedUserAsync();
        var client = await _factory.CreateAuthenticatedClientAsync();

        var response = await client.DeleteAsync($"/api/quotes/{id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // Expired token

    [Fact]
    public async Task CreateQuote_WithExpiredToken_Returns401WithInvalidTokenChallenge()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", AuthTestHelpers.CreateExpiredToken());

        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        AssertBearerChallenge(response);
        var parameter = response.Headers.WwwAuthenticate.Single().Parameter;
        Assert.NotNull(parameter);
        Assert.Contains("error=\"invalid_token\"", parameter);
        Assert.Contains("expired", parameter);
    }
    [Fact]
    
    public async Task Refresh_WithValidToken_RotatesRefreshToken()
    {
        var client = _factory.CreateClient();

        var originalTokens = await LoginWithTokensAsync();

        var response = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new { refreshToken = originalTokens.RefreshToken });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var body = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var newRefreshToken = body.RootElement
            .GetProperty("refresh_token")
            .GetString();

        Assert.False(string.IsNullOrWhiteSpace(newRefreshToken));
        Assert.NotEqual(originalTokens.RefreshToken, newRefreshToken);
    }

    [Fact]
    public async Task Refresh_WithUnknownToken_Returns401WithoutCreatingToken()
    {
        var client = _factory.CreateClient();
        var refreshToken = $"unknown-{Guid.NewGuid()}";
        int tokenCountBefore;

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            tokenCountBefore = await dbContext.RefreshTokens.CountAsync();
        }

        var response = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new { refreshToken });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        await using var verifyScope = _factory.Services.CreateAsyncScope();
        var verifyDbContext = verifyScope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();
        Assert.Equal(tokenCountBefore, await verifyDbContext.RefreshTokens.CountAsync());
        Assert.False(await verifyDbContext.RefreshTokens.AnyAsync(
            token => token.Token == TokenService.HashRefreshToken(refreshToken)));
    }

    [Fact]
    public async Task Refresh_WithExpiredPersistedToken_Returns401WithoutReplacement()
    {
        var client = _factory.CreateClient();
        var refreshToken = $"expired-{Guid.NewGuid()}";
        var tokenHash = TokenService.HashRefreshToken(refreshToken);
        var familyId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        _factory.Clock.UtcNow = now;

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await dbContext.Users.SingleAsync(
                item => item.Email == AuthTestHelpers.TestEmail);

            dbContext.RefreshTokens.Add(new RefreshToken(
                tokenHash,
                user.Id,
                familyId,
                now.UtcDateTime.AddMinutes(-1)));
            await dbContext.SaveChangesAsync();
        }

        var response = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new { refreshToken });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        await using var verifyScope = _factory.Services.CreateAsyncScope();
        var verifyDbContext = verifyScope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();
        var familyTokens = await verifyDbContext.RefreshTokens
            .AsNoTracking()
            .Where(token => token.FamilyId == familyId)
            .ToListAsync();

        var persistedToken = Assert.Single(familyTokens);
        Assert.Equal(tokenHash, persistedToken.Token);
        Assert.Null(persistedToken.RevokedAt);
        Assert.Null(persistedToken.ReplacedByToken);
    }

    [Fact]
    public async Task DeleteQuote_WithExpiredToken_Returns401()
    {
        var id = await CreateQuoteAsAuthenticatedUserAsync();
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", AuthTestHelpers.CreateExpiredToken());

        var response = await client.DeleteAsync($"/api/quotes/{id}");

        AssertBearerChallenge(response);
        Assert.Contains("error=\"invalid_token\"", response.Headers.WwwAuthenticate.Single().Parameter);
    }

	private async Task<(string AccessToken, string RefreshToken)> LoginWithTokensAsync()
{
    var response = await _anonymousClient.PostAsJsonAsync(
        "/api/auth/login",
        new
        {
            email = AuthTestHelpers.TestEmail,
            password = AuthTestHelpers.TestPassword
        });

    response.EnsureSuccessStatusCode();

    using var body = JsonDocument.Parse(
        await response.Content.ReadAsStringAsync());

    return (
        body.RootElement.GetProperty("access_token").GetString()!,
        body.RootElement.GetProperty("refresh_token").GetString()!
    );
}
[Fact]
public async Task Login_StoresHashedRefreshTokenInDatabase()
{
    var tokens = await LoginWithTokensAsync();

    await using var scope = _factory.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider
        .GetRequiredService<ApplicationDbContext>();

    var storedToken = await dbContext.RefreshTokens
        .SingleAsync(token =>
            token.Token == TokenService.HashRefreshToken(tokens.RefreshToken));

    Assert.NotEqual(tokens.RefreshToken, storedToken.Token);
    Assert.Equal(
        TokenService.HashRefreshToken(tokens.RefreshToken),
        storedToken.Token);

    Assert.True(storedToken.ExpiresAt > DateTime.UtcNow);
    Assert.Null(storedToken.RevokedAt);
}
    [Fact]
    public async Task CreateQuote_WithWrongScope_Returns403()
    {
        var client = _factory.CreateClient();

        var token = AuthTestHelpers.CreateTokenWithScopes(
            "collections.write");

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        var response = await client.PostAsJsonAsync(
            "/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
    [Fact]
public async Task Refresh_WhenOldTokenIsReused_RevokesTokenFamily()
{
    var client = _factory.CreateClient();

    var originalTokens = await LoginWithTokensAsync();

    // First refresh: original token is rotated.
    var firstResponse = await client.PostAsJsonAsync(
        "/api/auth/refresh",
        new { refreshToken = originalTokens.RefreshToken });

    Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);

    // Reuse the old token: this should revoke the entire family.
    var reuseResponse = await client.PostAsJsonAsync(
        "/api/auth/refresh",
        new { refreshToken = originalTokens.RefreshToken });

    Assert.Equal(HttpStatusCode.Unauthorized, reuseResponse.StatusCode);

    // The replacement token should now also be rejected.
    using var body = JsonDocument.Parse(
        await firstResponse.Content.ReadAsStringAsync());

    var replacementToken = body.RootElement
        .GetProperty("refresh_token")
        .GetString()!;

    var revokedResponse = await client.PostAsJsonAsync(
        "/api/auth/refresh",
        new { refreshToken = replacementToken });

    Assert.Equal(HttpStatusCode.Unauthorized, revokedResponse.StatusCode);
}

[Fact]
public async Task Logout_WithUnknownToken_Returns401WithoutCreatingToken()
{
    var client = _factory.CreateClient();
    var refreshToken = $"unknown-{Guid.NewGuid()}";
    int tokenCountBefore;

    await using (var scope = _factory.Services.CreateAsyncScope())
    {
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        tokenCountBefore = await dbContext.RefreshTokens.CountAsync();
    }

    var response = await client.PostAsJsonAsync(
        "/api/auth/logout",
        new { refreshToken });

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

    await using var verifyScope = _factory.Services.CreateAsyncScope();
    var verifyDbContext = verifyScope.ServiceProvider
        .GetRequiredService<ApplicationDbContext>();
    Assert.Equal(tokenCountBefore, await verifyDbContext.RefreshTokens.CountAsync());
    Assert.False(await verifyDbContext.RefreshTokens.AnyAsync(
        token => token.Token == TokenService.HashRefreshToken(refreshToken)));
}

[Fact]
public async Task Logout_WithValidToken_RevokesTokenAndRejectsReplay()
{
    var client = _factory.CreateClient();
    var tokens = await LoginWithTokensAsync();
    var tokenHash = TokenService.HashRefreshToken(tokens.RefreshToken);
    Guid familyId;

    await using (var scope = _factory.Services.CreateAsyncScope())
    {
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var persistedToken = await dbContext.RefreshTokens
            .AsNoTracking()
            .SingleAsync(token => token.Token == tokenHash);
        familyId = persistedToken.FamilyId;
    }

    var logoutResponse = await client.PostAsJsonAsync(
        "/api/auth/logout",
        new { refreshToken = tokens.RefreshToken });

    Assert.Equal(HttpStatusCode.OK, logoutResponse.StatusCode);

    await using (var scope = _factory.Services.CreateAsyncScope())
    {
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var revokedToken = await dbContext.RefreshTokens
            .AsNoTracking()
            .SingleAsync(token => token.Token == tokenHash);

        Assert.NotNull(revokedToken.RevokedAt);
        Assert.Null(revokedToken.ReplacedByToken);
        Assert.Equal(1, await dbContext.RefreshTokens.CountAsync(
            token => token.FamilyId == familyId));
    }

    var replayResponse = await client.PostAsJsonAsync(
        "/api/auth/logout",
        new { refreshToken = tokens.RefreshToken });

    Assert.Equal(HttpStatusCode.Unauthorized, replayResponse.StatusCode);

    await using var verifyScope = _factory.Services.CreateAsyncScope();
    var verifyDbContext = verifyScope.ServiceProvider
        .GetRequiredService<ApplicationDbContext>();
    var replayedToken = await verifyDbContext.RefreshTokens
        .AsNoTracking()
        .SingleAsync(token => token.Token == tokenHash);

    Assert.NotNull(replayedToken.RevokedAt);
    Assert.Equal(1, await verifyDbContext.RefreshTokens.CountAsync(
        token => token.FamilyId == familyId));
}

[Fact]
public async Task Refresh_WithLoggedOutToken_Returns401WithoutReplacement()
{
    var client = _factory.CreateClient();
    var tokens = await LoginWithTokensAsync();
    var tokenHash = TokenService.HashRefreshToken(tokens.RefreshToken);

    var logoutResponse = await client.PostAsJsonAsync(
        "/api/auth/logout",
        new { refreshToken = tokens.RefreshToken });
    Assert.Equal(HttpStatusCode.OK, logoutResponse.StatusCode);

    var refreshResponse = await client.PostAsJsonAsync(
        "/api/auth/refresh",
        new { refreshToken = tokens.RefreshToken });

    Assert.Equal(HttpStatusCode.Unauthorized, refreshResponse.StatusCode);

    await using var scope = _factory.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    var persistedToken = await dbContext.RefreshTokens
        .AsNoTracking()
        .SingleAsync(token => token.Token == tokenHash);

    Assert.NotNull(persistedToken.RevokedAt);
    Assert.Null(persistedToken.ReplacedByToken);
    Assert.Equal(1, await dbContext.RefreshTokens.CountAsync(
        token => token.FamilyId == persistedToken.FamilyId));
}
}
