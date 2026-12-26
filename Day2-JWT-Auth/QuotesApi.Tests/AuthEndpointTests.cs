using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using QuotesApi.Data;
using QuotesApi.Auth;
using QuotesApi.Models;


namespace QuotesApi.Tests;

[Collection("SQL Server collection")]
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
    public async Task CreateQuote_WithTokenExpiredSecondsAgo_Returns401BecauseClockSkewIsZero()
    {
        // The default JWT ClockSkew is 5 minutes, which would still accept this token.
        // ClockSkew = 0 makes the 15-minute lifetime exact: rejected as soon as exp passes.
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", AuthTestHelpers.CreateExpiredToken(expiredFor: TimeSpan.FromSeconds(2)));

        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        AssertBearerChallenge(response);
        Assert.Contains("expired", response.Headers.WwwAuthenticate.Single().Parameter);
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

    // Refresh-token times come from the injected IClock, not the wall clock.
    Assert.True(storedToken.ExpiresAt > _factory.Clock.UtcNow.UtcDateTime);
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

    // Refresh-token rotation: requirement evidence (see REFRESH-TOKEN-EVIDENCE.md)

    [Fact]
    public async Task Login_AccessToken_ExpiresExactly15MinutesAfterIssue()
    {
        var tokens = await LoginWithTokensAsync();

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(tokens.AccessToken);

        Assert.Equal(TimeSpan.FromMinutes(15), jwt.ValidTo - jwt.IssuedAt);
        Assert.Equal(jwt.IssuedAt, jwt.ValidFrom);
    }

    [Fact]
    public async Task Login_RefreshToken_ExpiresExactlySevenDaysAfterIssue()
    {
        var issuedAt = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        _factory.Clock.UtcNow = issuedAt;

        var tokens = await LoginWithTokensAsync();

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var stored = await dbContext.RefreshTokens
            .AsNoTracking()
            .SingleAsync(token => token.Token == TokenService.HashRefreshToken(tokens.RefreshToken));

        Assert.Equal(issuedAt.UtcDateTime.AddDays(7), stored.ExpiresAt);
    }

    [Fact]
    public async Task Refresh_AtSevenDayBoundary_AcceptsJustBeforeAndRejectsAtExpiry()
    {
        var client = _factory.CreateClient();
        var issuedAt = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        _factory.Clock.UtcNow = issuedAt;
        var beforeExpiryToken = (await LoginWithTokensAsync()).RefreshToken;
        var atExpiryToken = (await LoginWithTokensAsync()).RefreshToken;

        // One second before 7 days have passed the token is still valid.
        _factory.Clock.UtcNow = issuedAt.AddDays(7).AddSeconds(-1);
        var (beforeStatus, _, _) = await RefreshAsync(client, beforeExpiryToken);
        Assert.Equal(HttpStatusCode.OK, beforeStatus);

        // At exactly issue time + 7 days it is expired and nothing is issued.
        _factory.Clock.UtcNow = issuedAt.AddDays(7);
        var (atStatus, _, atRefreshToken) = await RefreshAsync(client, atExpiryToken);
        Assert.Equal(HttpStatusCode.Unauthorized, atStatus);
        Assert.Null(atRefreshToken);

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var expired = await dbContext.RefreshTokens.AsNoTracking()
            .SingleAsync(token => token.Token == TokenService.HashRefreshToken(atExpiryToken));
        Assert.Null(expired.RevokedAt);
        Assert.Null(expired.ReplacedByToken);
        Assert.Equal(1, await dbContext.RefreshTokens.CountAsync(token => token.FamilyId == expired.FamilyId));
    }

    [Fact]
    public async Task Logout_StampsRevokedAtFromClock()
    {
        var client = _factory.CreateClient();
        var loggedOutAt = new DateTimeOffset(2026, 12, 11, 8, 30, 0, TimeSpan.Zero);
        _factory.Clock.UtcNow = loggedOutAt.AddHours(-1);
        var tokens = await LoginWithTokensAsync();

        _factory.Clock.UtcNow = loggedOutAt;
        var response = await client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = tokens.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var stored = await dbContext.RefreshTokens.AsNoTracking()
            .SingleAsync(token => token.Token == TokenService.HashRefreshToken(tokens.RefreshToken));
        Assert.Equal(loggedOutAt.UtcDateTime, stored.RevokedAt);
        Assert.Null(stored.ReplacedByToken);
    }

    [Fact]
    public async Task Refresh_WithValidToken_RevokesOldTokenAndStoresReplacementHash()
    {
        var client = _factory.CreateClient();
        var loginAt = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        var rotatedAt = loginAt.AddHours(3);
        _factory.Clock.UtcNow = loginAt;
        var original = await LoginWithTokensAsync();

        _factory.Clock.UtcNow = rotatedAt;
        var (status, newAccessToken, newRefreshToken) = await RefreshAsync(client, original.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.NotEqual(original.RefreshToken, newRefreshToken);
        Assert.NotEqual(original.AccessToken, newAccessToken);

        var oldHash = TokenService.HashRefreshToken(original.RefreshToken);
        var newHash = TokenService.HashRefreshToken(newRefreshToken!);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var oldRow = await dbContext.RefreshTokens.AsNoTracking()
                .SingleAsync(token => token.Token == oldHash);
            var newRow = await dbContext.RefreshTokens.AsNoTracking()
                .SingleAsync(token => token.Token == newHash);

            // The old token is consumed at the rotation instant and points at its
            // replacement by hash.
            Assert.Equal(rotatedAt.UtcDateTime, oldRow.RevokedAt);
            Assert.Equal(newHash, oldRow.ReplacedByToken);
            Assert.Equal(loginAt.UtcDateTime.AddDays(7), oldRow.ExpiresAt);

            // The replacement is stored hashed, active, and in the same family.
            Assert.NotEqual(newRefreshToken, newRow.Token);
            Assert.Equal(64, newRow.Token.Length);
            Assert.Null(newRow.RevokedAt);
            Assert.Null(newRow.ReplacedByToken);
            Assert.Equal(oldRow.FamilyId, newRow.FamilyId);
            Assert.Equal(oldRow.UserId, newRow.UserId);

            // The replacement lives exactly 7 days from the rotation instant.
            Assert.Equal(rotatedAt.UtcDateTime.AddDays(7), newRow.ExpiresAt);

            // Neither raw value is stored anywhere.
            Assert.False(await dbContext.RefreshTokens.AnyAsync(token =>
                token.Token == original.RefreshToken ||
                token.Token == newRefreshToken ||
                token.ReplacedByToken == newRefreshToken));
        }

        // The new access token authorizes a protected endpoint.
        var authorized = _factory.CreateClient();
        authorized.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", newAccessToken);
        var created = await authorized.PostAsJsonAsync("/api/quotes", ValidQuote);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    [Fact]
    public async Task Refresh_WhenEarlierTokenInChainIsReused_RevokesEveryTokenInFamilyAndForcesLogin()
    {
        var client = _factory.CreateClient();

        var loginAt = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        var rotatedToBAt = loginAt.AddHours(1);
        var rotatedToCAt = loginAt.AddHours(2);
        var reusedAt = loginAt.AddHours(3);

        // Chain A -> B -> C in one family, plus an unrelated session.
        _factory.Clock.UtcNow = loginAt;
        var tokenA = (await LoginWithTokensAsync()).RefreshToken;
        var unrelatedSession = await LoginWithTokensAsync();
        _factory.Clock.UtcNow = rotatedToBAt;
        var (statusB, _, tokenB) = await RefreshAsync(client, tokenA);
        _factory.Clock.UtcNow = rotatedToCAt;
        var (statusC, _, tokenC) = await RefreshAsync(client, tokenB!);
        Assert.Equal(HttpStatusCode.OK, statusB);
        Assert.Equal(HttpStatusCode.OK, statusC);

        Guid familyId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            familyId = (await dbContext.RefreshTokens.AsNoTracking()
                .SingleAsync(token => token.Token == TokenService.HashRefreshToken(tokenA))).FamilyId;
        }

        // Reuse A, which was rotated two generations ago.
        _factory.Clock.UtcNow = reusedAt;
        var (reuseStatus, reuseAccess, reuseRefresh) = await RefreshAsync(client, tokenA);
        Assert.Equal(HttpStatusCode.Unauthorized, reuseStatus);
        Assert.Null(reuseAccess);
        Assert.Null(reuseRefresh);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var family = await dbContext.RefreshTokens.AsNoTracking()
                .Where(token => token.FamilyId == familyId)
                .ToListAsync();

            // Every token in the family is revoked and no new token was issued.
            Assert.Equal(3, family.Count);
            Assert.All(family, token => Assert.NotNull(token.RevokedAt));

            // The rotation chain is preserved: A -> B -> C, C was never rotated.
            var hashA = TokenService.HashRefreshToken(tokenA);
            var hashB = TokenService.HashRefreshToken(tokenB!);
            var hashC = TokenService.HashRefreshToken(tokenC!);
            var rowA = family.Single(token => token.Token == hashA);
            var rowB = family.Single(token => token.Token == hashB);
            var rowC = family.Single(token => token.Token == hashC);
            Assert.Equal(hashB, rowA.ReplacedByToken);
            Assert.Equal(hashC, rowB.ReplacedByToken);
            Assert.Null(rowC.ReplacedByToken);

            // Family revocation only stamps still-active rows: A and B keep their
            // rotation times, and C, the active token, is revoked at the reuse instant.
            Assert.Equal(rotatedToBAt.UtcDateTime, rowA.RevokedAt);
            Assert.Equal(rotatedToCAt.UtcDateTime, rowB.RevokedAt);
            Assert.Equal(reusedAt.UtcDateTime, rowC.RevokedAt);

            // Another family is not affected.
            var unrelated = await dbContext.RefreshTokens.AsNoTracking()
                .SingleAsync(token => token.Token == TokenService.HashRefreshToken(unrelatedSession.RefreshToken));
            Assert.Null(unrelated.RevokedAt);
        }

        // No token from the family can be used again, including the reused one.
        foreach (var token in new[] { tokenA, tokenB!, tokenC! })
        {
            var (status, _, _) = await RefreshAsync(client, token);
            Assert.Equal(HttpStatusCode.Unauthorized, status);
        }

        // The user has to authenticate again; a fresh login starts a new family.
        var relogin = await LoginWithTokensAsync();
        var (reloginRefreshStatus, _, _) = await RefreshAsync(client, relogin.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, reloginRefreshStatus);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var reloginRow = await dbContext.RefreshTokens.AsNoTracking()
                .SingleAsync(token => token.Token == TokenService.HashRefreshToken(relogin.RefreshToken));
            Assert.NotEqual(familyId, reloginRow.FamilyId);
        }
    }

    private static async Task<(HttpStatusCode Status, string? AccessToken, string? RefreshToken)> RefreshAsync(
        HttpClient client,
        string refreshToken)
    {
        var response = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });

        if (response.StatusCode != HttpStatusCode.OK)
            return (response.StatusCode, null, null);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (
            response.StatusCode,
            body.RootElement.GetProperty("access_token").GetString(),
            body.RootElement.GetProperty("refresh_token").GetString());
    }
}
