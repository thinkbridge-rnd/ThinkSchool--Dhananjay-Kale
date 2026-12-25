using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;

namespace QuotesApi.Tests;

public sealed class TestDatabaseGuardTests
{
    // ".invalid" is reserved (RFC 2606) and never resolves, so these tests cannot
    // reach a real server even if the guard is broken.
    private const string UnreachableSqlServer =
        "Server=guard-test.invalid;Database=GuardTestDatabase;User Id=guard-user;" +
        "Password=guard-secret;Connect Timeout=1;TrustServerCertificate=True";

    [Fact]
    public async Task Factories_UseTheirOwnGuardedInMemoryDatabase()
    {
        await using var first = new CustomWebApplicationFactory();
        await using var second = new CustomWebApplicationFactory();
        await using var cancellation = new CancellationWebApplicationFactory(CancellationPoint.Add);

        var names = new[]
        {
            await StartAndGetDatabaseNameAsync(first),
            await StartAndGetDatabaseNameAsync(second),
            await StartAndGetDatabaseNameAsync(cancellation)
        };

        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task Guard_AllowsOnlyTheExpectedDatabase_WithoutLeakingConnectionDetails()
    {
        using var database = new IsolatedSqliteDatabase("GuardTest");
        using var otherDatabase = new IsolatedSqliteDatabase("GuardTestOther");
        var guard = new TestDatabaseGuard(database.Name);

        // The same database written differently: other key order and an alias.
        await using (var equivalent = CreateContext(options => options.UseSqlite(
            $"Cache=Shared;Mode=Memory;Filename={database.Name}"), guard))
        {
            await equivalent.Database.OpenConnectionAsync();
        }

        // Same name, but a file on disk instead of the in-memory database.
        var filePath = Path.Combine(Path.GetTempPath(), $"{database.Name}.db");
        var unexpected = new Action<DbContextOptionsBuilder>[]
        {
            options => options.UseSqlServer(UnreachableSqlServer),
            options => options.UseSqlite($"Data Source={filePath}"),
            options => options.UseSqlite("Data Source=:memory:"),
            options => options.UseSqlite(otherDatabase.ConnectionString)
        };

        foreach (var configure in unexpected)
        {
            await using var context = CreateContext(configure, guard);

            AssertNoConnectionDetails(Assert.Throws<UnexpectedTestDatabaseException>(
                () => context.Database.OpenConnection()));
            AssertNoConnectionDetails(await Assert.ThrowsAsync<UnexpectedTestDatabaseException>(
                () => context.Database.OpenConnectionAsync()));
        }

        Assert.False(File.Exists(filePath));
    }

    [Fact]
    public void Startup_WithUnexpectedProvider_IsBlockedBeforeMigrationsConnect()
    {
        using var baseFactory = new CustomWebApplicationFactory();
        using var misconfigured = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("DatabaseProvider", "SqlServer");
            builder.UseSetting("ConnectionStrings:Quotes", UnreachableSqlServer);
        });

        var error = Assert.ThrowsAny<Exception>(() => misconfigured.CreateClient());

        var blocked = error;
        while (blocked is not null and not UnexpectedTestDatabaseException)
            blocked = blocked.InnerException;

        Assert.True(
            blocked is not null,
            $"Expected the guard to stop startup, but got {error.GetType().Name}.");
        AssertNoConnectionDetails(blocked);
    }

    private static async Task<string> StartAndGetDatabaseNameAsync(
        WebApplicationFactory<global::Program> factory)
    {
        using var client = factory.CreateClient(); // starts Program: migrations and seeding
        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // The settings Program sees are the factory's, whatever user-secrets contain.
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        Assert.Equal("Sqlite", configuration["DatabaseProvider"]);
        Assert.Equal(AuthTestHelpers.TestEmail, configuration["SeedUser:Email"]);
        Assert.True(configuration["Jwt:Key"] == AuthTestHelpers.Key, "Jwt:Key is not the test key.");

        // The application's own context carries the guard and uses the private database.
        var interceptors = dbContext.GetService<IDbContextOptions>()
            .FindExtension<CoreOptionsExtension>()?.Interceptors ?? [];
        Assert.Single(interceptors.OfType<TestDatabaseGuard>());

        var connection = Assert.IsType<SqliteConnection>(dbContext.Database.GetDbConnection());
        var settings = new SqliteConnectionStringBuilder(connection.ConnectionString);
        Assert.Equal(SqliteOpenMode.Memory, settings.Mode);

        // A fresh database: only the seeded test user, and no rows from other tests.
        Assert.Equal(
            [AuthTestHelpers.TestEmail],
            await dbContext.Users.Select(user => user.Email).ToArrayAsync());
        Assert.Equal(0, await dbContext.Quotes.IgnoreQueryFilters().CountAsync());

        return settings.DataSource;
    }

    private static ApplicationDbContext CreateContext(
        Action<DbContextOptionsBuilder> configure,
        TestDatabaseGuard guard)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>();
        configure(options);
        options.AddInterceptors(guard);
        return new ApplicationDbContext(options.Options);
    }

    private static void AssertNoConnectionDetails(Exception exception)
    {
        foreach (var detail in new[]
                 {
                     "guard-test.invalid", "GuardTest", "guard-user", "guard-secret", "Data Source", ".db"
                 })
        {
            Assert.DoesNotContain(detail, exception.Message, StringComparison.OrdinalIgnoreCase);
        }
    }
}
