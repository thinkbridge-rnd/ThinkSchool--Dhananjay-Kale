using System.Net;
using System.Net.Http.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Quotes.Tests.Integration.Support;
using QuotesApi.Auth;
using QuotesApi.Contracts;

namespace Quotes.Tests.Integration;

/// <summary>
/// POST /api/auth/login and POST /api/auth/logout (both anonymous).
/// Refresh rotation is in RefreshTokenIntegrationTests.
/// </summary>
public sealed class AuthenticationEndpointsIntegrationTests
{
    // ---- Login --------------------------------------------------------------

    [Fact]
    public async Task Login_WithValidCredentials_ReturnsTokenPairAndStoresOnlyHash()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email = IntegrationWebApplicationFactory.TestEmail,
            password = IntegrationWebApplicationFactory.TestPassword
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokens = await response.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(tokens);
        Assert.Equal(15 * 60, tokens.ExpiresIn);

        // The access token carries the user and both scopes.
        var userId = await factory.GetUserIdAsync();
        var jwt = new JsonWebToken(tokens.AccessToken);
        Assert.Equal(userId.ToString(), jwt.Subject);
        Assert.Equal(IntegrationWebApplicationFactory.TestEmail, jwt.GetClaim("email").Value);
        Assert.Equal(
            ["collections.write", "quotes.write"],
            jwt.Claims.Where(claim => claim.Type == "scope").Select(claim => claim.Value).Order());

        // Exactly one refresh-token row: the hash, never the raw value, 7 days from the fake clock.
        var row = Assert.Single(await factory.GetRefreshTokensAsync());
        Assert.Equal(TokenService.HashRefreshToken(tokens.RefreshToken), row.Token);
        Assert.NotEqual(tokens.RefreshToken, row.Token);
        Assert.Equal(userId, row.UserId);
        Assert.Equal(factory.Clock.UtcNow.UtcDateTime.AddDays(7), row.ExpiresAt);
        Assert.Null(row.RevokedAt);
        Assert.Null(row.ReplacedByToken);
    }

    [Fact]
    public async Task Login_WithEmailInDifferentCaseAndWhitespace_Succeeds()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        var tokens = await client.LoginAsync(email: "  TESTER@Example.COM ");

        Assert.Equal((await factory.GetUserIdAsync()).ToString(), new JsonWebToken(tokens.AccessToken).Subject);
    }

    [Theory]
    [InlineData(IntegrationWebApplicationFactory.TestEmail, "wrong-password")]
    [InlineData("nobody@example.com", IntegrationWebApplicationFactory.TestPassword)]
    public async Task Login_WithInvalidCredentials_ReturnsUnauthorizedAndStoresNoToken(string email, string password)
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized);
        Assert.Empty(await factory.GetRefreshTokensAsync());
    }

    [Theory]
    [InlineData("not-an-email", "any-password", "Email")]
    [InlineData(IntegrationWebApplicationFactory.TestEmail, "", "Password")]
    public async Task Login_WithInvalidFields_ReturnsValidationProblem(string email, string password, string field)
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });

        await response.AssertValidationProblemAsync(field);
        Assert.Empty(await factory.GetRefreshTokensAsync());
    }

    // ---- Logout -------------------------------------------------------------

    [Fact]
    public async Task Logout_WithActiveRefreshToken_RevokesWithoutReplacement()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync();
        factory.Clock.Advance(TimeSpan.FromHours(2));

        var response = await client.LogoutAsync(tokens.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var row = await factory.GetRefreshTokenRowAsync(tokens.RefreshToken);
        Assert.Equal(factory.Clock.UtcNow.UtcDateTime, row.RevokedAt);
        Assert.Null(row.ReplacedByToken); // logout is not a rotation
    }

    [Fact]
    public async Task Refresh_AfterLogout_ReturnsUnauthorizedWithoutRevokingOtherSessions()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();
        var loggedOut = await client.LoginAsync();
        var otherSession = await client.LoginAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.LogoutAsync(loggedOut.RefreshToken)).StatusCode);

        var response = await client.RefreshAsync(loggedOut.RefreshToken);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized);
        // A logged-out token is "revoked", not "reused": nothing else is revoked.
        Assert.Null((await factory.GetRefreshTokenRowAsync(otherSession.RefreshToken)).RevokedAt);
        Assert.Equal(HttpStatusCode.OK, (await client.RefreshAsync(otherSession.RefreshToken)).StatusCode);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("already-logged-out")]
    [InlineData("rotated")]
    public async Task Logout_WithInactiveToken_ReturnsUnauthorized(string state)
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync();
        string presented;
        string? replacement = null;

        switch (state)
        {
            case "unknown":
                presented = "this-token-was-never-issued";
                break;
            case "already-logged-out":
                Assert.Equal(HttpStatusCode.OK, (await client.LogoutAsync(tokens.RefreshToken)).StatusCode);
                presented = tokens.RefreshToken;
                break;
            default:
                var refreshed = await (await client.RefreshAsync(tokens.RefreshToken))
                    .Content.ReadFromJsonAsync<RefreshResponse>();
                replacement = refreshed!.RefreshToken;
                presented = tokens.RefreshToken;
                break;
        }

        var response = await client.LogoutAsync(presented);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized);
        if (replacement is not null)
        {
            // Logging out with a consumed token does not touch its replacement.
            Assert.Null((await factory.GetRefreshTokenRowAsync(replacement)).RevokedAt);
        }
    }

    [Fact]
    public async Task Logout_WithEmptyToken_ReturnsValidationProblem()
    {
        using var factory = new IntegrationWebApplicationFactory();
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync();

        var response = await client.LogoutAsync("");

        await response.AssertValidationProblemAsync("RefreshToken");
        Assert.Null((await factory.GetRefreshTokenRowAsync(tokens.RefreshToken)).RevokedAt);
    }
}
