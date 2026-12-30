using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Quotes.Tests.Integration.Support;
using QuotesApi.Auth;
using QuotesApi.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Quotes.Tests.Integration;

/// <summary>
/// POST /api/auth/login and POST /api/auth/logout (both anonymous).
/// Refresh rotation is in RefreshTokenIntegrationTests.
/// </summary>
[Collection("SQL Server collection")]
public sealed class AuthenticationEndpointsIntegrationTests : IAsyncLifetime
{
    private readonly MsSqlContainerFixture _fixture;
    private SqlServerTestDatabase? _database;
    private IntegrationWebApplicationFactory? _factory;

    public AuthenticationEndpointsIntegrationTests(MsSqlContainerFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _database = await SqlServerTestDatabase.CreateAsync(_fixture);

        _factory = new IntegrationWebApplicationFactory(
            _database.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        _factory?.Dispose();

        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }
    // ---- Login --------------------------------------------------------------

    [Fact]
    public async Task Login_WithValidCredentials_ReturnsTokenPairAndStoresOnlyHash()
    {
        var factory = _factory!;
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

        var passwordHash = await factory.WithDbContextAsync(db => db.Users
            .Where(user => user.Email == IntegrationWebApplicationFactory.TestEmail)
            .Select(user => user.PasswordHash)
            .SingleAsync());

        Assert.NotEqual(IntegrationWebApplicationFactory.TestPassword, passwordHash);

        Assert.True(BCrypt.Net.BCrypt.Verify(
            IntegrationWebApplicationFactory.TestPassword,
            passwordHash));
    }

    [Fact]
    public async Task LoginAndRefresh_WithSevenMinuteLifetime_ReturnUsableTokensWithThatExpiry()
    {
        await using var app = _factory!.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Jwt:AccessTokenLifetime"] = "00:07:00" })));
        using var client = app.CreateClient();

        var login = await client.LoginAsync();
        AssertSevenMinutes(login.AccessToken, login.ExpiresIn);

        var response = await client.RefreshAsync(login.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var refreshed = (await response.Content.ReadFromJsonAsync<RefreshResponse>())!;
        AssertSevenMinutes(refreshed.AccessToken, refreshed.ExpiresIn);

        // CreateQuoteAsync asserts that the protected endpoint accepts the token.
        await client.UseBearer(refreshed.AccessToken).CreateQuoteAsync();

        static void AssertSevenMinutes(string accessToken, int expiresIn)
        {
            var jwt = new JsonWebToken(accessToken);
            Assert.Equal(TimeSpan.FromMinutes(7), jwt.ValidTo - jwt.IssuedAt);
            Assert.Equal(420, expiresIn);
        }
    }

    [Fact]
    public async Task Login_WithEmailInDifferentCaseAndWhitespace_Succeeds()
    {
        var factory = _factory!;
        using var client = factory.CreateClient();

        var tokens = await client.LoginAsync(email: "  TESTER@Example.COM ");

        Assert.Equal((await factory.GetUserIdAsync()).ToString(), new JsonWebToken(tokens.AccessToken).Subject);
    }

    [Theory]
    [InlineData(IntegrationWebApplicationFactory.TestEmail, "wrong-password")]
    [InlineData("nobody@example.com", IntegrationWebApplicationFactory.TestPassword)]
    public async Task Login_WithInvalidCredentials_ReturnsUnauthorizedAndStoresNoToken(string email, string password)
    {
        var factory = _factory!;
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
        var factory = _factory!;
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });

        await response.AssertValidationProblemAsync(field);
        Assert.Empty(await factory.GetRefreshTokensAsync());
    }

    // ---- Logout -------------------------------------------------------------

    [Fact]
    public async Task Logout_WithActiveRefreshToken_RevokesWithoutReplacement()
    {
        var factory = _factory!;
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
        var factory = _factory!;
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
        var factory = _factory!;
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
        var factory = _factory!;
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync();

        var response = await client.LogoutAsync("");

        await response.AssertValidationProblemAsync("RefreshToken");
        Assert.Null((await factory.GetRefreshTokenRowAsync(tokens.RefreshToken)).RevokedAt);
    }
}
