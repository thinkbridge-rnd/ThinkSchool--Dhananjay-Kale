using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Quotes.Tests.Integration.Support;
using QuotesApi.Auth;
using QuotesApi.Contracts;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace Quotes.Tests.Integration;

/// <summary>
/// Behaviour that only a real SQL Server can show. The SQLite tests cannot
/// reproduce any of it: SQLite ignores nvarchar(n) lengths, compares text
/// binary by default, stores dates as text and serialises all writers on a
/// single in-memory connection.
///
/// Each test creates its own database on the shared container, boots the real
/// Program against it (migrations applied at start-up) and seeds its own data.
/// </summary>
[Collection("SQL Server collection")]
public sealed class SqlServerBehaviourTests : IDisposable
{
    // Observed on mcr.microsoft.com/mssql/server:2022-latest (16.0.4335.5):
    // server and database default collation. Asserted from the catalog, not assumed.
    private const string ExpectedEmailCollation = "SQL_Latin1_General_CP1_CI_AS";

    private readonly MsSqlContainerFixture _fixture;
    private readonly CancellationTokenSource _timeout = new(TimeSpan.FromMinutes(3));

    public SqlServerBehaviourTests(MsSqlContainerFixture fixture)
    {
        _fixture = fixture;
    }

    private CancellationToken Ct => _timeout.Token;

    public void Dispose() => _timeout.Dispose();

    // ---------------------------------------------------------------- collation

    [Theory]
    [InlineData("TESTER@EXAMPLE.COM")]
    [InlineData("Tester@Example.Com")]
    [InlineData("tester@example.com   ")]
    public async Task UsersEmailUniqueIndex_UnderCaseInsensitiveCollation_RejectsCaseAndTrailingSpaceVariants(
        string variant)
    {
        await using var database = await SqlServerTestDatabase.CreateAsync(_fixture, Ct);
        using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateClient(); // migrates and seeds tester@example.com

        await factory.WithDbContextAsync(async db =>
        {
            // The configured collation of Users.Email, inherited from the database.
            var columnCollation = await db.Database.SqlQuery<string>($"""
                SELECT collation_name AS Value FROM sys.columns
                WHERE object_id = OBJECT_ID(N'dbo.Users') AND name = N'Email'
                """).SingleAsync(Ct);
            var databaseCollation = await db.Database.SqlQuery<string>(
                $"SELECT CAST(DATABASEPROPERTYEX(DB_NAME(), 'Collation') AS nvarchar(128)) AS Value")
                .SingleAsync(Ct);
            Assert.Equal(ExpectedEmailCollation, columnCollation);
            Assert.Equal(ExpectedEmailCollation, databaseCollation);

            // Control: a genuinely different email is accepted by the index.
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO Users (Email, PasswordHash) VALUES ({"other@example.com"}, {"hash"})", Ct);

            // User.NormalizeEmail would lower-case and trim, so the variant is written
            // directly. Under _CI_ the index treats it as the seeded address, and SQL
            // Server ignores trailing spaces when comparing. SQLite (binary) would
            // accept every one of these rows.
            var error = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
                $"INSERT INTO Users (Email, PasswordHash) VALUES ({variant}, {"hash"})", Ct));
            Assert.Equal(SqlServerErrors.DuplicateKeyInUniqueIndex, SqlServerErrors.NumberOf(error));

            var emails = await db.Users.Select(user => user.Email).ToListAsync(Ct);
            Assert.Equal(
                ["other@example.com", IntegrationWebApplicationFactory.TestEmail],
                emails.Order(StringComparer.Ordinal));
        });
    }

    // ------------------------------------------------- nvarchar length and Unicode

    [Fact]
    public async Task CreateQuote_UnicodeAuthorAndTextAtExactColumnLength_RoundTripWithoutTruncation()
    {
        await using var database = await SqlServerTestDatabase.CreateAsync(_fixture, Ct);
        using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        // Lengths are UTF-16 code units, which is what both the domain (string.Length)
        // and nvarchar(n) count. Surrogate pairs (emoji, math letters) use two each.
        var author = PadTo("Мария Склодовская 王小明 𝔄𝔡𝔞 😀 Ægir", Quote.MaxAuthorLength, 'ß');
        var text = PadTo("Line one 😀🎉 «quoted» 日本語\nLine two 𝄞 ✓", Quote.MaxTextLength, 'ж');
        Assert.Equal(200, author.Length);
        Assert.Equal(1000, text.Length);

        var created = await client.CreateQuoteAsync(author, text);
        Assert.Equal(author, created.Author);
        Assert.Equal(text, created.Text);

        var fetched = await client.GetFromJsonAsync<QuoteResponse>($"/api/quotes/{created.Id}", Ct);
        Assert.Equal(created, fetched);

        await factory.WithDbContextAsync(async db =>
        {
            // Measured in the column itself: nvarchar stores 2 bytes per UTF-16
            // unit, so the full values were kept (a varchar column would have
            // replaced the non-Latin characters with '?').
            var stored = await db.Quotes.AsNoTracking().SingleAsync(row => row.Id == created.Id, Ct);
            Assert.Equal((author, text), (stored.Author, stored.Text));
            Assert.Equal(400, await db.Database.SqlQuery<int>(
                $"SELECT CAST(DATALENGTH(Author) AS int) AS Value FROM Quotes WHERE Id = {created.Id}")
                .SingleAsync(Ct));
            Assert.Equal(2000, await db.Database.SqlQuery<int>(
                $"SELECT CAST(DATALENGTH(Text) AS int) AS Value FROM Quotes WHERE Id = {created.Id}")
                .SingleAsync(Ct));

            // One unit over the column size is refused by SQL Server itself, so the
            // schema and the domain limits agree. SQLite would store it silently.
            var authorTooLong = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
                $"INSERT INTO Quotes (Author, Text, IsDeleted) VALUES ({author + "x"}, {"ok"}, 0)", Ct));
            Assert.Equal(SqlServerErrors.StringTruncated, SqlServerErrors.NumberOf(authorTooLong));

            var textTooLong = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
                $"INSERT INTO Quotes (Author, Text, IsDeleted) VALUES ({"ok"}, {text + "x"}, 0)", Ct));
            Assert.Equal(SqlServerErrors.StringTruncated, SqlServerErrors.NumberOf(textTooLong));

            Assert.Equal(1, await db.Quotes.IgnoreQueryFilters().CountAsync(Ct));
        });
    }

    // ------------------------------------------------------ datetime2 precision

    [Fact]
    public async Task RefreshTokenExpiry_IsStoredAndComparedOnServerAtFullDatetime2Precision()
    {
        await using var database = await SqlServerTestDatabase.CreateAsync(_fixture, Ct);
        using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateClient();

        // A sub-millisecond issue time: SQL Server's legacy datetime (1/300 s)
        // would round this and break both assertions below.
        var issuedAt = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero).AddTicks(1_234_567);
        var expiresAt = issuedAt.UtcDateTime + TokenService.RefreshTokenLifetime;

        factory.Clock.UtcNow = issuedAt;
        var first = await client.LoginAsync();
        var second = await client.LoginAsync();

        var stored = await factory.GetRefreshTokenRowAsync(first.RefreshToken);
        Assert.Equal(expiresAt.Ticks, stored.ExpiresAt.Ticks);

        // One tick before expiry. RefreshAsync's conditional UPDATE re-checks
        // "ExpiresAt > @now" inside SQL Server; it only matches if neither the
        // column nor the parameter lost precision.
        var oneTickBefore = expiresAt.AddTicks(-1);
        factory.Clock.UtcNow = new DateTimeOffset(oneTickBefore, TimeSpan.Zero);
        var refreshed = await client.RefreshAsync(first.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);

        var rotated = await factory.GetRefreshTokenRowAsync(first.RefreshToken);
        Assert.Equal(oneTickBefore.Ticks, rotated.RevokedAt?.Ticks);
        Assert.NotNull(rotated.ReplacedByToken);

        // Exactly at expiry the second session is rejected and left untouched.
        factory.Clock.UtcNow = new DateTimeOffset(expiresAt, TimeSpan.Zero);
        var expired = await client.RefreshAsync(second.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        Assert.Null((await factory.GetRefreshTokenRowAsync(second.RefreshToken)).RevokedAt);
    }

    // -------------------------------------------------------------- transactions

    [Fact]
    public async Task RefreshRotation_WhenReplacementInsertFails_RollsBackTheRevocation()
    {
        await using var database = await SqlServerTestDatabase.CreateAsync(_fixture, Ct);
        using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateClient();

        var tokens = await client.LoginAsync();

        // Make the replacement INSERT fail with a statement-level error (547) while
        // the revoking UPDATE still succeeds: WITH NOCHECK skips the existing row,
        // the UPDATE sets RevokedAt (satisfies the check) and the new, active row
        // has RevokedAt = NULL (violates it). XACT_ABORT is off, so SQL Server
        // leaves the transaction open: only the application's rotation
        // transaction can undo the revoke that already ran.
        await factory.WithDbContextAsync(db => db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE RefreshTokens WITH NOCHECK ADD CONSTRAINT CK_RefreshTokens_TestOnly_NoNewRows CHECK (RevokedAt IS NOT NULL)",
            Ct));

        var failed = await client.RefreshAsync(tokens.RefreshToken);
        await failed.AssertProblemAsync(HttpStatusCode.InternalServerError);

        // The UPDATE that revoked the token was rolled back with the failed INSERT.
        var afterFailure = await factory.GetRefreshTokenRowAsync(tokens.RefreshToken);
        Assert.Null(afterFailure.RevokedAt);
        Assert.Null(afterFailure.ReplacedByToken);
        Assert.Single(await factory.GetRefreshTokensAsync());

        await factory.WithDbContextAsync(db => db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE RefreshTokens DROP CONSTRAINT CK_RefreshTokens_TestOnly_NoNewRows", Ct));

        // The user is not locked out: the same token still rotates normally, and
        // it is not mistaken for reuse.
        var retried = await client.RefreshAsync(tokens.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        var replacement = (await retried.Content.ReadFromJsonAsync<RefreshResponse>(Ct))!;

        var rotated = await factory.GetRefreshTokenRowAsync(tokens.RefreshToken);
        Assert.Equal(TokenService.HashRefreshToken(replacement.RefreshToken), rotated.ReplacedByToken);
        Assert.Null((await factory.GetRefreshTokenRowAsync(replacement.RefreshToken)).RevokedAt);
    }

    // ------------------------------------------------------- unique / primary key

    [Fact]
    public async Task AddSameQuoteFromTwoConcurrentUnitsOfWork_CompositePrimaryKeyRejectsTheSecondWriter()
    {
        await using var database = await SqlServerTestDatabase.CreateAsync(_fixture, Ct);
        using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        var quote = await client.CreateQuoteAsync();
        var collection = await client.CreateCollectionAsync();

        // Two requests that load the collection before either has saved: both pass
        // Collection.AddItem's in-memory duplicate check. Done with two real
        // repository scopes so the interleaving is deterministic.
        await using var scopeA = factory.Services.CreateAsyncScope();
        await using var scopeB = factory.Services.CreateAsyncScope();
        var repositoryA = scopeA.ServiceProvider.GetRequiredService<ICollectionRepository>();
        var repositoryB = scopeB.ServiceProvider.GetRequiredService<ICollectionRepository>();

        var viewA = (await repositoryA.GetByIdAsync(collection.Id, Ct))!;
        var viewB = (await repositoryB.GetByIdAsync(collection.Id, Ct))!;

        var addedAtA = new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc).AddTicks(7_654_321);
        viewA.AddItem(quote.Id, addedAtA);
        viewB.AddItem(quote.Id, addedAtA.AddSeconds(1));

        await repositoryA.UpdateAsync(viewA, Ct);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => repositoryB.UpdateAsync(viewB, Ct));
        Assert.Equal(SqlServerErrors.UniqueConstraintViolation, SqlServerErrors.NumberOf(error));

        // First writer wins; its AddedAt survives with full datetime2(7) precision.
        var item = Assert.Single(await factory.GetCollectionItemsAsync());
        Assert.Equal((collection.Id, quote.Id), (item.CollectionId, item.QuoteId));
        Assert.Equal(addedAtA.Ticks, item.AddedAt.Ticks);
    }

    // ------------------------------------------------------------- foreign keys

    [Fact]
    public async Task RefreshTokensForeignKey_RejectsOrphanRowsAndCascadesWhenUserIsDeleted()
    {
        await using var database = await SqlServerTestDatabase.CreateAsync(_fixture, Ct);
        using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateClient();

        var otherUserId = await factory.CreateUserAsync(TestData.SecondUserEmail, TestData.SecondUserPassword);
        var seededSession = await client.LoginAsync();
        var otherSession = await client.LoginAsync(TestData.SecondUserEmail, TestData.SecondUserPassword);

        await factory.WithDbContextAsync(async db =>
        {
            db.RefreshTokens.Add(new RefreshToken(
                TokenService.HashRefreshToken("orphan"), userId: 999_999, Guid.NewGuid(), DateTime.UtcNow));
            var orphan = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
            Assert.Equal(SqlServerErrors.ConstraintConflict, SqlServerErrors.NumberOf(orphan));
        });

        // ExecuteDelete bypasses EF's change tracker, so only the database's
        // ON DELETE CASCADE can remove the user's tokens.
        await factory.WithDbContextAsync(db =>
            db.Users.Where(user => user.Id == otherUserId).ExecuteDeleteAsync(Ct));

        var remaining = await factory.GetRefreshTokensAsync();
        var row = Assert.Single(remaining);
        Assert.Equal(TokenService.HashRefreshToken(seededSession.RefreshToken), row.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.RefreshAsync(otherSession.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.RefreshAsync(seededSession.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task CollectionItemsForeignKey_RejectsOrphanItemsAndCascadesWhenCollectionIsDeleted()
    {
        await using var database = await SqlServerTestDatabase.CreateAsync(_fixture, Ct);
        using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        var (client, _) = await factory.CreateAuthenticatedClientAsync();
        using var disposeAtEnd = client;

        var quote = await client.CreateQuoteAsync();
        var deletedByRepository = await client.CreateCollectionAsync("Deleted by repository");
        var deletedInDatabase = await client.CreateCollectionAsync("Deleted in database");
        var kept = await client.CreateCollectionAsync("Kept");
        foreach (var collection in new[] { deletedByRepository, deletedInDatabase, kept })
        {
            Assert.Equal(HttpStatusCode.OK, (await client.AddCollectionItemAsync(collection.Id, quote.Id)).StatusCode);
        }

        await factory.WithDbContextAsync(async db =>
        {
            var orphan = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
                $"INSERT INTO CollectionItems (CollectionId, QuoteId, AddedAt) VALUES ({999_999}, {quote.Id}, {DateTime.UtcNow})",
                Ct));
            Assert.Equal(SqlServerErrors.ConstraintConflict, SqlServerErrors.NumberOf(orphan));
        });

        // The application's own delete path.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<ICollectionRepository>();
            Assert.True(await repository.DeleteAsync(deletedByRepository.Id, Ct));
        }

        // A set-based delete that EF does not track: only the FK cascade removes the items.
        await factory.WithDbContextAsync(db =>
            db.Collections.Where(collection => collection.Id == deletedInDatabase.Id).ExecuteDeleteAsync(Ct));

        var items = await factory.GetCollectionItemsAsync();
        var item = Assert.Single(items);
        Assert.Equal(kept.Id, item.CollectionId);
        Assert.Equal(1, await factory.WithDbContextAsync(db =>
            db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM CollectionItems").SingleAsync(Ct)));
    }

    private static string PadTo(string value, int length, char filler)
    {
        var builder = new StringBuilder(value);
        while (builder.Length < length)
            builder.Append(filler);
        return builder.ToString();
    }
}
