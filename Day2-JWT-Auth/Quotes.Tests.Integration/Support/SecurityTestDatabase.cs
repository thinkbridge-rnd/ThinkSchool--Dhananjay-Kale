using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using QuotesApi.Data;
using QuotesApi.Models;

namespace Quotes.Tests.Integration.Support;

/// <summary>
/// A private SQL Server database per test, for tests that use RefreshTokenService
/// directly instead of through the API host. The refresh workflow relies on a
/// transaction and a conditional set-based UPDATE (ExecuteUpdateAsync), so the
/// security state is persisted for real, on the schema built by the SQL Server
/// migrations. Every context carries the <see cref="SqlServerTestDatabaseGuard"/>.
/// </summary>
public sealed class SecurityTestDatabase : IAsyncDisposable
{
    private readonly SqlServerTestDatabase _database;
    private readonly DbContextOptions<ApplicationDbContext> _options;

    private SecurityTestDatabase(SqlServerTestDatabase database, DbContextOptions<ApplicationDbContext> options)
    {
        _database = database;
        _options = options;
    }

    public static async Task<SecurityTestDatabase> CreateAsync(
        MsSqlContainerFixture fixture,
        IInterceptor? interceptor = null)
    {
        var sqlServerDatabase = await SqlServerTestDatabase.CreateAsync(fixture);
        try
        {
            var builder = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlServer(
                    sqlServerDatabase.ConnectionString,
                    sql => sql.MigrationsAssembly("QuotesApi.SqlServerMigrations"))
                .AddInterceptors(new SqlServerTestDatabaseGuard(sqlServerDatabase.ConnectionString));
            if (interceptor is not null)
                builder.AddInterceptors(interceptor);

            var database = new SecurityTestDatabase(sqlServerDatabase, builder.Options);

            await using var context = database.NewContext();
            await context.Database.MigrateAsync();

            return database;
        }
        catch
        {
            await sqlServerDatabase.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// A fresh context on its own connection, so assertions read what was
    /// committed, not tracked memory.
    /// </summary>
    public ApplicationDbContext NewContext() => new(_options);

    public async Task<User> AddUserAsync(string email)
    {
        await using var context = NewContext();
        var user = new User(email, "not-a-real-bcrypt-hash");
        context.Users.Add(user);
        await context.SaveChangesAsync();
        return user;
    }

    /// <summary>
    /// Stores a token whose user does not exist. The foreign key forbids that, so it
    /// is disabled for this insert only, in this throwaway database, and is enforced
    /// again for every later write.
    /// </summary>
    public async Task AddOrphanedTokenAsync(RefreshToken token)
    {
        await using var context = NewContext();
        await context.Database.ExecuteSqlRawAsync(
            "ALTER TABLE [RefreshTokens] NOCHECK CONSTRAINT [FK_RefreshTokens_Users_UserId]");
        context.RefreshTokens.Add(token);
        await context.SaveChangesAsync();
        await context.Database.ExecuteSqlRawAsync(
            "ALTER TABLE [RefreshTokens] CHECK CONSTRAINT [FK_RefreshTokens_Users_UserId]");
    }

    public async Task<List<RefreshToken>> TokensInFamilyAsync(Guid familyId)
    {
        await using var context = NewContext();
        return await context.RefreshTokens
            .AsNoTracking()
            .Where(token => token.FamilyId == familyId)
            .OrderBy(token => token.Id)
            .ToListAsync();
    }

    public async Task<RefreshToken?> FindByHashAsync(string tokenHash)
    {
        await using var context = NewContext();
        return await context.RefreshTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(token => token.Token == tokenHash);
    }

    public async Task<int> CountTokensAsync()
    {
        await using var context = NewContext();
        return await context.RefreshTokens.CountAsync();
    }

    public ValueTask DisposeAsync() => _database.DisposeAsync();
}
