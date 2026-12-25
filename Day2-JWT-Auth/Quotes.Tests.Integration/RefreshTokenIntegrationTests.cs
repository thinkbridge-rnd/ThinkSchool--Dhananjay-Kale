using System.Net;
using System.Net.Http.Json;
using Quotes.Tests.Integration.Support;
using QuotesApi.Auth;
using QuotesApi.Contracts;

namespace Quotes.Tests.Integration;

/// <summary>
/// POST /api/auth/refresh on SQLite (runs without Docker). Refresh-token times
/// come from IClock, so expiry is driven by the factory's FakeClock.
/// The parallel-race case stays in RefreshTokenSqlServerTests.
/// </summary>
[Collection("SQL Server collection")]
public sealed class RefreshTokenIntegrationTests : IAsyncLifetime
{
    private readonly MsSqlContainerFixture _fixture;
    private SqlServerTestDatabase? _database;
    private IntegrationWebApplicationFactory? _factory;

    public RefreshTokenIntegrationTests(MsSqlContainerFixture fixture)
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
    private static async Task<RefreshResponse> RefreshOkAsync(HttpClient client, string token)
    {
        var response = await client.RefreshAsync(token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RefreshResponse>())!;
    }

    [Fact]
    public async Task Refresh_WithActiveToken_RotatesAndLinksReplacement()
    {
        var factory = _factory!;
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();
        factory.Clock.Advance(TimeSpan.FromHours(1));
        var rotatedAt = factory.Clock.UtcNow.UtcDateTime;

        var refreshed = await RefreshOkAsync(client, login.RefreshToken);

        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);
        Assert.NotEqual(login.AccessToken, refreshed.AccessToken);
        Assert.Equal(15 * 60, refreshed.ExpiresIn);

        var oldRow = await factory.GetRefreshTokenRowAsync(login.RefreshToken);
        var newRow = await factory.GetRefreshTokenRowAsync(refreshed.RefreshToken);
        Assert.Equal(rotatedAt, oldRow.RevokedAt);
        Assert.Equal(TokenService.HashRefreshToken(refreshed.RefreshToken), oldRow.ReplacedByToken);
        Assert.Equal(oldRow.FamilyId, newRow.FamilyId);
        Assert.Equal(rotatedAt.AddDays(7), newRow.ExpiresAt);
        Assert.Null(newRow.RevokedAt);
        Assert.Equal(2, (await factory.GetRefreshTokensAsync()).Count);
    }

    [Fact]
    public async Task Refresh_IssuedAccessToken_AuthorizesProtectedEndpoint()
    {
        var factory = _factory!;
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();
        var refreshed = await RefreshOkAsync(client, login.RefreshToken);

        using var authed = factory.CreateClient().UseBearer(refreshed.AccessToken);
        var response = await authed.PostAsJsonAsync("/api/quotes", new { author = "Rotated", text = "Issued by refresh." });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_AfterSuccessfulRotation_RejectsOldTokenAndRevokesFamily()
    {
        var factory = _factory!;
        using var client = factory.CreateClient();
        var tokenA = (await client.LoginAsync()).RefreshToken;
        var tokenB = (await RefreshOkAsync(client, tokenA)).RefreshToken;
        var tokenC = (await RefreshOkAsync(client, tokenB)).RefreshToken;
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        var detectedAt = factory.Clock.UtcNow.UtcDateTime;

        // Replay of an already-rotated token.
        var replay = await client.RefreshAsync(tokenA);

        await replay.AssertProblemAsync(HttpStatusCode.Unauthorized);

        // The whole family is revoked; the active token (C) at detection time.
        var rowA = await factory.GetRefreshTokenRowAsync(tokenA);
        var rowB = await factory.GetRefreshTokenRowAsync(tokenB);
        var rowC = await factory.GetRefreshTokenRowAsync(tokenC);
        Assert.All(new[] { rowA, rowB, rowC }, row => Assert.NotNull(row.RevokedAt));
        Assert.Equal(detectedAt, rowC.RevokedAt);

        // The audit chain is preserved.
        Assert.Equal(TokenService.HashRefreshToken(tokenB), rowA.ReplacedByToken);
        Assert.Equal(TokenService.HashRefreshToken(tokenC), rowB.ReplacedByToken);
        Assert.Null(rowC.ReplacedByToken);

        // The legitimate holder of C must log in again.
        await (await client.RefreshAsync(tokenC)).AssertProblemAsync(HttpStatusCode.Unauthorized);
        Assert.Equal(3, (await factory.GetRefreshTokensAsync()).Count); // nothing new issued
    }

    [Fact]
    public async Task Refresh_ReuseInOneFamily_LeavesOtherSessionsUsable()
    {
        var factory = _factory!;
        using var client = factory.CreateClient();
        await factory.CreateUserAsync(TestData.SecondUserEmail, TestData.SecondUserPassword);

        var compromised = (await client.LoginAsync()).RefreshToken;
        var sameUserOtherSession = (await client.LoginAsync()).RefreshToken;
        var otherUser = (await client.LoginAsync(TestData.SecondUserEmail, TestData.SecondUserPassword)).RefreshToken;

        await RefreshOkAsync(client, compromised);
        await (await client.RefreshAsync(compromised)).AssertProblemAsync(HttpStatusCode.Unauthorized);

        Assert.Null((await factory.GetRefreshTokenRowAsync(sameUserOtherSession)).RevokedAt);
        Assert.Null((await factory.GetRefreshTokenRowAsync(otherUser)).RevokedAt);
        await RefreshOkAsync(client, sameUserOtherSession);
        await RefreshOkAsync(client, otherUser);
    }

    [Theory]
    [InlineData("random")]
    [InlineData("stored-hash")]
    public async Task Refresh_WithUnrecognisedToken_ReturnsUnauthorizedAndChangesNothing(string kind)
    {
        var factory = _factory!;
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();

        // "stored-hash": what an attacker with a copy of the RefreshTokens table would hold.
        var presented = kind == "random"
            ? "dGhpcy10b2tlbi13YXMtbmV2ZXItaXNzdWVk"
            : TokenService.HashRefreshToken(login.RefreshToken);

        var response = await client.RefreshAsync(presented);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized);
        var row = Assert.Single(await factory.GetRefreshTokensAsync());
        Assert.Null(row.RevokedAt);
        Assert.Null(row.ReplacedByToken);
    }

    [Fact]
    public async Task Refresh_AtSevenDayExpiry_ReturnsUnauthorizedWithoutRevoking()
    {
        var factory = _factory!;
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();

        factory.Clock.Advance(TimeSpan.FromDays(7)); // exactly ExpiresAt

        var response = await client.RefreshAsync(login.RefreshToken);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized);
        var row = Assert.Single(await factory.GetRefreshTokensAsync()); // no replacement issued
        Assert.Null(row.RevokedAt);
        Assert.Null(row.ReplacedByToken);
    }

    [Fact]
    public async Task Refresh_OneTickBeforeExpiry_Succeeds()
    {
        var factory = _factory!;
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();

        factory.Clock.Advance(TimeSpan.FromDays(7) - TimeSpan.FromTicks(1));

        await RefreshOkAsync(client, login.RefreshToken);
    }

    [Fact]
    public async Task Refresh_WithEmptyToken_ReturnsValidationProblem()
    {
        var factory = _factory!;
        using var client = factory.CreateClient();

        var response = await client.RefreshAsync("");

        await response.AssertValidationProblemAsync("RefreshToken");
    }
}
