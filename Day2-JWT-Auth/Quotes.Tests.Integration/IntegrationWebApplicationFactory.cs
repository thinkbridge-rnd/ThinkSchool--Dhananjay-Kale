using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using QuotesApi.Abstractions;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

/// <summary>
/// Boots the real QuotesApi (Program) in an in-memory test host.
///
/// SQLite mode (parameterless constructor, used by every ordinary test):
/// the factory owns one private <c>DataSource=:memory:</c> connection. A plain
/// :memory: database (no shared cache, no name) exists only inside that one
/// connection object, so no other factory, test or connection can reach it.
/// The production DbContext registration is removed and re-registered on that
/// connection, so the application can never fall back to quotes.db.
/// The real Program applies the EF Core migrations to it at start-up.
///
/// SQL Server mode (connection-string constructor, Testcontainers tests):
/// the production registration is kept and pointed at the container through
/// configuration (DatabaseProvider=SqlServer), exactly as before.
///
/// In both modes only IClock is replaced (FakeClock). Authentication,
/// authorization, middleware, endpoints and migrations are the real ones.
/// </summary>
public sealed class IntegrationWebApplicationFactory
    : WebApplicationFactory<global::Program>
{
    public const string TestEmail = "tester@example.com";
    public const string TestPassword = "Correct-Horse-Battery-Staple-1";

    public const string JwtIssuer = "QuotesApi.Tests";
    public const string JwtAudience = "QuotesApi.Tests";
    public const string JwtKey =
        "test-only-signing-key-that-is-at-least-256-bits-long";

    private readonly string? _sqlServerConnectionString;
    private readonly SqliteConnection? _connection;

    public FakeClock Clock { get; } = new();

    /// <summary>SQLite in-memory database private to this factory.</summary>
    public IntegrationWebApplicationFactory()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
    }

    /// <summary>Use this constructor for SQL Server (Testcontainers) tests.</summary>
    public IntegrationWebApplicationFactory(string sqlServerConnectionString)
    {
        _sqlServerConnectionString = sqlServerConnectionString;
    }

    /// <summary>The factory's private SQLite connection (null in SQL Server mode).</summary>
    public SqliteConnection? SqliteConnection => _connection;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var useSqlServer = _sqlServerConnectionString is not null;

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                // In SQLite mode this value is never used: the DbContext is
                // re-registered on the private connection below.
                ["ConnectionStrings:Quotes"] = useSqlServer
                    ? _sqlServerConnectionString
                    : "Data Source=:memory:",
                ["DatabaseProvider"] = useSqlServer ? "SqlServer" : "Sqlite",
                ["Jwt:Issuer"] = JwtIssuer,
                ["Jwt:Audience"] = JwtAudience,
                ["Jwt:Key"] = JwtKey,
                ["Jwt:AccessTokenMinutes"] = "15",
                ["SeedUser:Email"] = TestEmail,
                ["SeedUser:Password"] = TestPassword,
                // Test-host logging only: the Development profile logs every SQL
                // command at Debug, which buries test output.
                ["Serilog:MinimumLevel:Override:Microsoft.EntityFrameworkCore.Database.Command"] = "Warning",
                ["Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command"] = "Warning"
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            if (!useSqlServer)
            {
                // Remove the production registration (options and the
                // UseSqlite(connectionString) configuration action) and bind the
                // context to this factory's private connection.
                services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
                services.AddDbContext<ApplicationDbContext>(
                    options => options.UseSqlite(_connection!));
            }
        });
    }

    /// <summary>Runs <paramref name="action"/> with a fresh DbContext from the app's container.</summary>
    public async Task<T> WithDbContextAsync<T>(Func<ApplicationDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await action(dbContext);
    }

    public Task WithDbContextAsync(Func<ApplicationDbContext, Task> action) =>
        WithDbContextAsync(async dbContext =>
        {
            await action(dbContext);
            return true;
        });

    /// <summary>
    /// Adds a user the same way the production seeder does (BCrypt hash), so it
    /// can sign in through the real /api/auth/login endpoint. There is no
    /// registration endpoint. Returns the new user's id.
    /// </summary>
    public Task<int> CreateUserAsync(string email, string password) =>
        WithDbContextAsync(async dbContext =>
        {
            var user = new User(email, BCrypt.Net.BCrypt.HashPassword(password));
            dbContext.Users.Add(user);
            await dbContext.SaveChangesAsync();
            return user.Id;
        });

    /// <summary>The JWT settings the running host validates tokens against.</summary>
    public JwtOptions JwtOptions =>
        Services.GetRequiredService<IOptions<JwtOptions>>().Value;

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            _connection?.Dispose();
        }
    }
}
