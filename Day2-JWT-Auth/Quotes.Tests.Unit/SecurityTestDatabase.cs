using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using QuotesApi.Data;
using QuotesApi.Models;

namespace Quotes.Tests.Unit;

/// <summary>
/// A private in-process SQLite :memory: database per test. The refresh workflow
/// relies on a transaction and a conditional set-based UPDATE (ExecuteUpdateAsync),
/// which the EF InMemory provider cannot run and a mocked DbContext would fake away,
/// so the security state is persisted for real. No files, no network, no shared state.
/// </summary>
public sealed class SecurityTestDatabase : IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<ApplicationDbContext> _options;

    private SecurityTestDatabase(SqliteConnection connection, DbContextOptions<ApplicationDbContext> options)
    {
        _connection = connection;
        _options = options;
    }

    public static async Task<SecurityTestDatabase> CreateAsync(IInterceptor? interceptor = null)
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var builder = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection);
        if (interceptor is not null)
            builder.AddInterceptors(interceptor);

        var database = new SecurityTestDatabase(connection, builder.Options);

        await using var context = database.NewContext();
        await context.Database.EnsureCreatedAsync();

        return database;
    }

    /// <summary>A fresh context, so assertions read what was persisted, not tracked memory.</summary>
    public ApplicationDbContext NewContext() => new(_options);

    public async Task<User> AddUserAsync(string email)
    {
        await using var context = NewContext();
        var user = new User(email, "not-a-real-bcrypt-hash");
        context.Users.Add(user);
        await context.SaveChangesAsync();
        return user;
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

    public async ValueTask DisposeAsync() => await _connection.DisposeAsync();
}
