using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;

namespace QuotesApi.Tests;

[Collection("SQL Server collection")]
public sealed class TestDatabaseGuardTests(MsSqlContainerFixture sqlServer)
{
    // ".invalid" is reserved (RFC 2606) and never resolves, so these tests cannot
    // reach a real server even if the guard is broken.
    private const string UnreachableSqlServer =
        "Server=guard-test.invalid;Database=GuardTestDatabase;User Id=guard-user;" +
        "Password=guard-secret;Connect Timeout=1;TrustServerCertificate=True";

    [Fact]
    public async Task Factories_UseTheirOwnGuardedDatabase()
    {
        await using var first = new CustomWebApplicationFactory(sqlServer);
        await using var second = new CustomWebApplicationFactory(sqlServer);
        await using var cancellation = new CancellationWebApplicationFactory(
            sqlServer, CancellationPoint.Add);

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
        using var database = new IsolatedSqlServerDatabase(sqlServer);
        using var otherDatabase = new IsolatedSqlServerDatabase(sqlServer);
        var guard = new SqlServerTestDatabaseGuard(database.ConnectionString);
        var expected = new SqlConnectionStringBuilder(database.ConnectionString);

        // The same database written differently: other key order and aliases.
        await using (var equivalent = CreateContext(options => options.UseSqlServer(
            $"PWD={expected.Password};UID={expected.UserID};TrustServerCertificate=True;" +
            $"Database={expected.InitialCatalog};Server={expected.DataSource}"), guard))
        {
            await equivalent.Database.OpenConnectionAsync();
        }

        await using var otherProvider = new OtherProviderConnection($"Data Source={database.Name}.db");
        var sameNameOnAnotherServer = new SqlConnectionStringBuilder(UnreachableSqlServer)
        {
            InitialCatalog = database.Name
        }.ConnectionString;
        var unexpected = new Action<DbContextOptionsBuilder>[]
        {
            options => options.UseSqlServer(UnreachableSqlServer),
            options => options.UseSqlServer(sameNameOnAnotherServer),
            options => options.UseSqlServer(sqlServer.ConnectionString), // master on the container
            options => options.UseSqlServer(otherDatabase.ConnectionString),
            options => options.UseSqlServer(otherProvider)
        };

        foreach (var configure in unexpected)
        {
            await using var context = CreateContext(configure, guard);

            AssertNoConnectionDetails(Assert.Throws<UnexpectedIntegrationDatabaseException>(
                () => context.Database.OpenConnection()));
            AssertNoConnectionDetails(await Assert.ThrowsAsync<UnexpectedIntegrationDatabaseException>(
                () => context.Database.OpenConnectionAsync()));
        }

        Assert.Equal(0, otherProvider.OpenAttempts);
    }

    [Fact]
    public void Startup_WithUnexpectedProvider_IsBlockedBeforeMigrationsConnect()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"GuardTest-{Guid.NewGuid():N}.db");

        // An unsupported provider is rejected by the application itself. SQL Server
        // on another server is valid configuration, so the guard has to stop it.
        foreach (var (provider, connectionString, isExpected) in new (string, string, Func<Exception, bool>)[]
                 {
                     ("Sqlite", $"Data Source={filePath}", exception =>
                         exception is InvalidOperationException
                         && exception.Message.StartsWith("DatabaseProvider 'Sqlite' is not supported.", StringComparison.Ordinal)),
                     ("SqlServer", UnreachableSqlServer, exception =>
                         exception is UnexpectedIntegrationDatabaseException)
                 })
        {
            using var baseFactory = new CustomWebApplicationFactory(sqlServer);
            using var misconfigured = baseFactory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("DatabaseProvider", provider);
                builder.UseSetting("ConnectionStrings:Quotes", connectionString);
            });

            var error = Assert.ThrowsAny<Exception>(() => misconfigured.CreateClient());

            var blocked = error;
            while (blocked is not null && !isExpected(blocked))
                blocked = blocked.InnerException;

            Assert.True(
                blocked is not null,
                $"Expected startup to be blocked for {provider}, but got {error.GetType().Name}.");
            AssertNoConnectionDetails(blocked);
        }

        // No database file was created either.
        Assert.False(File.Exists(filePath));
    }

    private static async Task<string> StartAndGetDatabaseNameAsync(
        WebApplicationFactory<global::Program> factory)
    {
        using var client = factory.CreateClient(); // starts Program: migrations and seeding
        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // The settings Program sees are the factory's, whatever user-secrets contain.
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        Assert.Equal("SqlServer", configuration["DatabaseProvider"]);
        Assert.Equal(AuthTestHelpers.TestEmail, configuration["SeedUser:Email"]);
        Assert.True(configuration["Jwt:Key"] == AuthTestHelpers.Key, "Jwt:Key is not the test key.");

        // The application's own context carries the guard and uses the private database.
        var interceptors = dbContext.GetService<IDbContextOptions>()
            .FindExtension<CoreOptionsExtension>()?.Interceptors ?? [];
        Assert.Single(interceptors.OfType<SqlServerTestDatabaseGuard>());

        var connection = Assert.IsType<SqlConnection>(dbContext.Database.GetDbConnection());
        Assert.StartsWith("QuotesTest_", connection.Database, StringComparison.Ordinal);

        // A fresh database: only the seeded test user, and no rows from other tests.
        Assert.Equal(
            [AuthTestHelpers.TestEmail],
            await dbContext.Users.Select(user => user.Email).ToArrayAsync());
        Assert.Equal(0, await dbContext.Quotes.IgnoreQueryFilters().CountAsync());

        return connection.Database;
    }

    private static ApplicationDbContext CreateContext(
        Action<DbContextOptionsBuilder> configure,
        SqlServerTestDatabaseGuard guard)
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
                     "guard-test.invalid", "GuardTest", "QuotesTest_", "guard-user", "guard-secret", "Data Source", ".db"
                 })
        {
            Assert.DoesNotContain(detail, exception.Message, StringComparison.OrdinalIgnoreCase);
        }
    }
}
