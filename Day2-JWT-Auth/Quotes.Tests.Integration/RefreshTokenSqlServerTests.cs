using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Auth;
using QuotesApi.Data;
using Xunit;

namespace Quotes.Tests.Integration;

// Runs refresh-token rotation and reuse detection against a real SQL Server
// (Testcontainers), so the conditional UPDATE, the family-wide ExecuteUpdate and
// the rotation transaction are proven on the production database engine.
[Collection("SQL Server collection")]
public sealed class RefreshTokenSqlServerTests
{
    private readonly MsSqlContainerFixture _fixture;

    public RefreshTokenSqlServerTests(MsSqlContainerFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task RotationAndReuse_OnSqlServer_RevokesEveryTokenInFamily()
    {
        await using var database = await TestDatabase.CreateAsync(_fixture);
        using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateClient();

        var rotatedAt = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        factory.Clock.UtcNow = rotatedAt.AddHours(-1);
        var tokenA = await LoginAsync(client);
        var unrelated = await LoginAsync(client);

        factory.Clock.UtcNow = rotatedAt;
        var (statusB, tokenB) = await RefreshAsync(client, tokenA);
        var (statusC, tokenC) = await RefreshAsync(client, tokenB!);
        Assert.Equal(HttpStatusCode.OK, statusB);
        Assert.Equal(HttpStatusCode.OK, statusC);

        var (reuseStatus, reuseToken) = await RefreshAsync(client, tokenA);
        Assert.Equal(HttpStatusCode.Unauthorized, reuseStatus);
        Assert.Null(reuseToken);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var rowA = await FindAsync(dbContext, tokenA);
            var family = await dbContext.RefreshTokens.AsNoTracking()
                .Where(token => token.FamilyId == rowA.FamilyId)
                .ToListAsync();

            Assert.Equal(3, family.Count);
            Assert.All(family, token => Assert.NotNull(token.RevokedAt));
            Assert.Equal(TokenService.HashRefreshToken(tokenB!), rowA.ReplacedByToken);
            Assert.Equal(
                TokenService.HashRefreshToken(tokenC!),
                (await FindAsync(dbContext, tokenB!)).ReplacedByToken);
            Assert.Equal(rotatedAt.UtcDateTime.AddDays(7), (await FindAsync(dbContext, tokenC!)).ExpiresAt);
            Assert.Null((await FindAsync(dbContext, unrelated)).RevokedAt);
        }

        foreach (var token in new[] { tokenA, tokenB!, tokenC! })
        {
            var (status, _) = await RefreshAsync(client, token);
            Assert.Equal(HttpStatusCode.Unauthorized, status);
        }

        var (unrelatedStatus, _) = await RefreshAsync(client, unrelated);
        Assert.Equal(HttpStatusCode.OK, unrelatedStatus);
    }

    [Fact]
    public async Task ConcurrentRefreshWithSameToken_OnSqlServer_OnlyOneWinsAndFamilyIsRevoked()
    {
        await using var database = await TestDatabase.CreateAsync(_fixture);
        using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateClient();

        // Several rounds raise the chance of a real overlap; the invariants must
        // hold whichever request reaches the database first.
        for (var round = 0; round < 5; round++)
        {
            var token = await LoginAsync(client);

            var results = await Task.WhenAll(
                RefreshAsync(client, token),
                RefreshAsync(client, token));

            Assert.Single(results, result => result.Status == HttpStatusCode.OK);
            Assert.Single(results, result => result.Status == HttpStatusCode.Unauthorized);

            await using var scope = factory.Services.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var original = await FindAsync(dbContext, token);
            var family = await dbContext.RefreshTokens.AsNoTracking()
                .Where(row => row.FamilyId == original.FamilyId)
                .ToListAsync();

            // Exactly one replacement was issued, and the losing request was
            // treated as reuse, so the winner's replacement is revoked too.
            Assert.Equal(2, family.Count);
            Assert.All(family, row => Assert.NotNull(row.RevokedAt));
            var winnerToken = results.Single(result => result.Status == HttpStatusCode.OK).RefreshToken!;
            Assert.Equal(TokenService.HashRefreshToken(winnerToken), original.ReplacedByToken);
        }
    }

    private static async Task<RefreshTokenRow> FindAsync(ApplicationDbContext dbContext, string rawToken)
    {
        var hash = TokenService.HashRefreshToken(rawToken);
        var row = await dbContext.RefreshTokens.AsNoTracking().SingleAsync(token => token.Token == hash);
        return new RefreshTokenRow(row.FamilyId, row.ExpiresAt, row.RevokedAt, row.ReplacedByToken);
    }

    private static async Task<string> LoginAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email = IntegrationWebApplicationFactory.TestEmail,
            password = IntegrationWebApplicationFactory.TestPassword
        });
        response.EnsureSuccessStatusCode();

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("refresh_token").GetString()!;
    }

    private static async Task<(HttpStatusCode Status, string? RefreshToken)> RefreshAsync(
        HttpClient client,
        string refreshToken)
    {
        var response = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });
        if (response.StatusCode != HttpStatusCode.OK)
            return (response.StatusCode, null);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (response.StatusCode, body.RootElement.GetProperty("refresh_token").GetString());
    }

    private sealed record RefreshTokenRow(
        Guid FamilyId,
        DateTime ExpiresAt,
        DateTime? RevokedAt,
        string? ReplacedByToken);

    // A throwaway database per test, created and dropped on the shared container.
    private sealed class TestDatabase : IAsyncDisposable
    {
        private readonly SqlConnection _adminConnection;
        private readonly string _name;

        private TestDatabase(SqlConnection adminConnection, string name, string connectionString)
        {
            _adminConnection = adminConnection;
            _name = name;
            ConnectionString = connectionString;
        }

        public string ConnectionString { get; }

        public static async Task<TestDatabase> CreateAsync(MsSqlContainerFixture fixture)
        {
            var name = $"QuotesRefresh_{Guid.NewGuid():N}";
            var adminConnection = new SqlConnection(
                new SqlConnectionStringBuilder(fixture.Container.GetConnectionString())
                {
                    InitialCatalog = "master"
                }.ConnectionString);
            await adminConnection.OpenAsync();

            await using (var create = adminConnection.CreateCommand())
            {
                create.CommandText = $"CREATE DATABASE [{name}]";
                await create.ExecuteNonQueryAsync();
            }

            var connectionString = new SqlConnectionStringBuilder(fixture.Container.GetConnectionString())
            {
                InitialCatalog = name
            }.ConnectionString;

            return new TestDatabase(adminConnection, name, connectionString);
        }

        public async ValueTask DisposeAsync()
        {
            await using (var drop = _adminConnection.CreateCommand())
            {
                drop.CommandText = $"""
                    ALTER DATABASE [{_name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{_name}];
                    """;
                await drop.ExecuteNonQueryAsync();
            }

            await _adminConnection.DisposeAsync();
        }
    }
}
