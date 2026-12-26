using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Quotes.Tests.Integration.Support;
using QuotesApi.Data;

namespace Quotes.Tests.Integration;

[Collection("SQL Server collection")]
public sealed class SqlServerTestDatabaseGuardTests(MsSqlContainerFixture fixture)
{
    // ".invalid" is reserved (RFC 2606) and never resolves, so the blocked cases
    // cannot reach a real server even if the guard is broken.
    private const string ExpectedServer = "guard-test.invalid,14330";
    private const string ExpectedDatabase = "QuotesTest_0123456789abcdef0123456789abcdef";
    private const string OtherDatabase = "QuotesTest_fedcba9876543210fedcba9876543210";

    [Fact]
    public async Task Startup_OnContainerDatabase_IsGuardedAndIgnoresExternalSettings()
    {
        await using var database = await SqlServerTestDatabase.CreateAsync(fixture);
        using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateClient(); // starts Program: migrations and seeding

        await factory.WithDbContextAsync(async db =>
        {
            // The application's own context carries exactly one guard.
            var interceptors = db.GetService<IDbContextOptions>()
                .FindExtension<CoreOptionsExtension>()?.Interceptors ?? [];
            Assert.Single(interceptors.OfType<SqlServerTestDatabaseGuard>());

            // The guard let startup migrate and seed the expected database.
            Assert.Equal(database.Name, db.Database.GetDbConnection().Database);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Equal(
                [IntegrationWebApplicationFactory.TestEmail],
                await db.Users.Select(user => user.Email).ToArrayAsync());
        });

        var configuration = factory.Services.GetRequiredService<IConfiguration>();
        foreach (var key in new[]
                 {
                     "Entra:TenantId", "Entra:Audience",
                     "OpenTelemetry:Otlp:Endpoint", "OpenTelemetry:Otlp:Protocol",
                     "OTEL_EXPORTER_OTLP_ENDPOINT", "OTEL_EXPORTER_OTLP_PROTOCOL"
                 })
        {
            Assert.True(string.IsNullOrEmpty(configuration[key]), $"{key} is not blank.");
        }
    }

    [Fact]
    public async Task Startup_OnAnotherDatabase_IsBlockedBeforeMigrationsAndSeeding()
    {
        // Both databases really exist on the container, so without the guard
        // startup would succeed and create tables in the wrong one.
        await using var expected = await SqlServerTestDatabase.CreateAsync(fixture);
        await using var other = await SqlServerTestDatabase.CreateAsync(fixture);
        using var baseFactory = new IntegrationWebApplicationFactory(expected.ConnectionString);
        using var misconfigured = baseFactory.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:Quotes", other.ConnectionString));

        var error = Assert.ThrowsAny<Exception>(() => misconfigured.CreateClient());

        var blocked = error;
        while (blocked is not null and not UnexpectedIntegrationDatabaseException)
            blocked = blocked.InnerException;

        Assert.True(
            blocked is not null,
            $"Expected the guard to stop startup, but got {error.GetType().Name}.");
        AssertNoConnectionDetails(blocked, other.ConnectionString);

        await using var connection = new SqlConnection(other.ConnectionString);
        await connection.OpenAsync();
        await using var countTables = connection.CreateCommand();
        countTables.CommandText = "SELECT COUNT(*) FROM sys.tables";
        Assert.Equal(0, await countTables.ExecuteScalarAsync());
    }

    [Theory]
    [InlineData("server")]
    [InlineData("port")]
    [InlineData("database")]
    [InlineData("provider")]
    public async Task Guard_WhenTargetDiffers_BlocksSyncAndAsyncOpen(string difference)
    {
        var actual = difference switch
        {
            "server" => ConnectionString("other-guard-test.invalid,14330", ExpectedDatabase),
            "port" => ConnectionString("guard-test.invalid,14331", ExpectedDatabase),
            "database" => ConnectionString(ExpectedServer, OtherDatabase),
            _ => "Data Source=other-provider-test"
        };
        await using var otherProvider = new OtherProviderConnection(actual);

        var options = new DbContextOptionsBuilder<ApplicationDbContext>();
        if (difference == "provider")
            options.UseSqlServer(otherProvider); // not a SqlConnection
        else
            options.UseSqlServer(actual);
        options.AddInterceptors(
            new SqlServerTestDatabaseGuard(ConnectionString(ExpectedServer, ExpectedDatabase)));

        await using var context = new ApplicationDbContext(options.Options);

        // The reason proves which check stopped the connection.
        var reason = difference switch
        {
            "provider" => "provider is not SQL Server",
            "database" => "not the database owned by this test factory",
            _ => "not the expected test server and port"
        };

        var sync = Assert.Throws<UnexpectedIntegrationDatabaseException>(
            () => context.Database.OpenConnection());
        var async = await Assert.ThrowsAsync<UnexpectedIntegrationDatabaseException>(
            () => context.Database.OpenConnectionAsync());

        foreach (var exception in new[] { sync, async })
        {
            Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
            AssertNoConnectionDetails(exception, actual);
        }

        Assert.Equal(0, otherProvider.OpenAttempts);
    }

    [Fact]
    public void Factory_WithNonGeneratedTarget_IsRejectedBeforeStartup()
    {
        var rejected = new[]
        {
            ConnectionString(ExpectedServer, "master"),
            ConnectionString(ExpectedServer, "QuotesProduction"),
            ConnectionString(ExpectedServer, "QuotesTest_123"),
            ConnectionString(ExpectedServer, ExpectedDatabase + "0"),
            ConnectionString("guard-test.invalid", ExpectedDatabase),
            ConnectionString(@"guard-test.invalid\SQLEXPRESS", ExpectedDatabase)
        };

        foreach (var connectionString in rejected)
        {
            var exception = Assert.Throws<UnexpectedIntegrationDatabaseException>(
                () => new IntegrationWebApplicationFactory(connectionString));
            AssertNoConnectionDetails(exception, connectionString);
        }
    }

    private static string ConnectionString(string server, string database) =>
        new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = database,
            UserID = "guard-user",
            Password = "guard-secret",
            ConnectTimeout = 1,
            TrustServerCertificate = true
        }.ConnectionString;

    private static void AssertNoConnectionDetails(Exception exception, string connectionString)
    {
        // DbConnectionStringBuilder reads any provider's connection string.
        var settings = new System.Data.Common.DbConnectionStringBuilder { ConnectionString = connectionString };

        foreach (var key in new[] { "Data Source", "Initial Catalog", "User ID", "Password" })
        {
            if (settings.TryGetValue(key, out var value))
                Assert.DoesNotContain(value.ToString()!, exception.Message, StringComparison.OrdinalIgnoreCase);
        }
    }
}
