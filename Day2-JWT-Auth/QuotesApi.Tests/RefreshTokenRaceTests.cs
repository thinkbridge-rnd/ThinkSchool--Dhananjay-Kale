using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Tests;

[Collection("SQL Server collection")]
public sealed class RefreshTokenRaceTests(MsSqlContainerFixture sqlServer)
{
    [Fact]
    public async Task Refresh_WhenUserIsDeletedAfterTokenLookup_Returns401()
    {
        var interceptor = new DeleteUserBeforeLookupInterceptor();
        using var factory = new CustomWebApplicationFactory(sqlServer)
        {
            CommandInterceptor = interceptor
        };
        using var client = factory.CreateClient();
        var refreshToken = await LoginForRefreshTokenAsync(client);
        interceptor.Arm();

        var response = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new { refreshToken });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(interceptor.WasTriggered);

        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(await dbContext.Users.ToListAsync());
        Assert.Empty(await dbContext.RefreshTokens.ToListAsync());
    }

    [Fact]
    public async Task Refresh_WhenAnotherRequestConsumesToken_RejectsAndRevokesFamily()
    {
        var interceptor = new SimulateConcurrentRefreshInterceptor();
        using var factory = new CustomWebApplicationFactory(sqlServer)
        {
            CommandInterceptor = interceptor
        };
        using var client = factory.CreateClient();
        var refreshToken = await LoginForRefreshTokenAsync(client);
        var tokenHash = TokenService.HashRefreshToken(refreshToken);
        Guid familyId;
        var siblingTokenHash = TokenService.HashRefreshToken(
            $"sibling-{Guid.NewGuid()}");

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var originalToken = await dbContext.RefreshTokens
                .AsNoTracking()
                .SingleAsync(token => token.Token == tokenHash);
            familyId = originalToken.FamilyId;

            dbContext.RefreshTokens.Add(new RefreshToken(
                siblingTokenHash,
                originalToken.UserId,
                familyId,
                DateTime.UtcNow.AddDays(1)));
            await dbContext.SaveChangesAsync();
        }

        interceptor.Arm(tokenHash);

        var response = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new { refreshToken });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(interceptor.WasTriggered);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyDbContext = verifyScope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();
        var familyTokens = await verifyDbContext.RefreshTokens
            .AsNoTracking()
            .Where(token => token.FamilyId == familyId)
            .ToListAsync();

        Assert.Equal(2, familyTokens.Count);
        Assert.All(familyTokens, token => Assert.NotNull(token.RevokedAt));
        Assert.Contains(
            familyTokens,
            token => token.Token == tokenHash &&
                token.ReplacedByToken == "concurrent-winner");
        Assert.Contains(
            familyTokens,
            token => token.Token == siblingTokenHash);
    }

    private static async Task<string> LoginForRefreshTokenAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new
            {
                email = AuthTestHelpers.TestEmail,
                password = AuthTestHelpers.TestPassword
            });
        response.EnsureSuccessStatusCode();

        using var body = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        return body.RootElement
            .GetProperty("refresh_token")
            .GetString()!;
    }

    private sealed class DeleteUserBeforeLookupInterceptor : DbCommandInterceptor
    {
        private int _armed;

        public bool WasTriggered { get; private set; }

        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        public override async ValueTask<InterceptionResult<DbDataReader>>
            ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref _armed) == 1 &&
                command.CommandText.Contains(
                    "FROM [Users]",
                    StringComparison.OrdinalIgnoreCase) &&
                Interlocked.Exchange(ref _armed, 0) == 1)
            {
                await using var deleteCommand = command.Connection!.CreateCommand();
                deleteCommand.Transaction = command.Transaction;
                deleteCommand.CommandText = "DELETE FROM [Users]";
                await deleteCommand.ExecuteNonQueryAsync(cancellationToken);
                WasTriggered = true;
            }

            return result;
        }
    }

    private sealed class SimulateConcurrentRefreshInterceptor
        : DbCommandInterceptor
    {
        private string? _tokenHash;

        public bool WasTriggered { get; private set; }

        public void Arm(string tokenHash) => _tokenHash = tokenHash;

        public override async ValueTask<InterceptionResult<int>>
            NonQueryExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
        {
            // EF Core on SQL Server: UPDATE [r] SET ... FROM [RefreshTokens] AS [r] ...
            var tokenHash =
                command.CommandText.StartsWith("UPDATE ", StringComparison.OrdinalIgnoreCase) &&
                command.CommandText.Contains(
                    "FROM [RefreshTokens]",
                    StringComparison.OrdinalIgnoreCase)
                ? Interlocked.Exchange(ref _tokenHash, null)
                : null;
            if (tokenHash is not null)
            {
                await using var updateCommand = command.Connection!.CreateCommand();
                updateCommand.Transaction = command.Transaction;
                updateCommand.CommandText =
                    """
                    UPDATE [RefreshTokens]
                    SET [RevokedAt] = SYSUTCDATETIME(),
                        [ReplacedByToken] = @replacement
                    WHERE [Token] = @tokenHash
                    """;

                var replacementParameter = updateCommand.CreateParameter();
                replacementParameter.ParameterName = "@replacement";
                replacementParameter.Value = "concurrent-winner";
                updateCommand.Parameters.Add(replacementParameter);

                var tokenParameter = updateCommand.CreateParameter();
                tokenParameter.ParameterName = "@tokenHash";
                tokenParameter.Value = tokenHash;
                updateCommand.Parameters.Add(tokenParameter);

                var updated = await updateCommand.ExecuteNonQueryAsync(
                    cancellationToken);
                WasTriggered = updated == 1;
            }

            return result;
        }
    }
}
