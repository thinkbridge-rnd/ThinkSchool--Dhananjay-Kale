using System.Data.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;

namespace QuotesApi.Tests;

/// <summary>
/// A uniquely named in-memory SQLite database. SQLite drops a shared in-memory
/// database when its last connection closes, so one connection stays open until
/// this object is disposed.
/// </summary>
internal sealed class IsolatedSqliteDatabase : IDisposable
{
    private readonly SqliteConnection _keepAliveConnection;

    public string Name { get; }

    public string ConnectionString { get; }

    public IsolatedSqliteDatabase(string namePrefix)
    {
        Name = $"{namePrefix}-{Guid.NewGuid():N}";
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Name,
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared
        }.ConnectionString;

        _keepAliveConnection = new SqliteConnection(ConnectionString);
        _keepAliveConnection.Open();
    }

    public void Dispose() => _keepAliveConnection.Dispose();
}

/// <summary>
/// Stops EF Core before it opens a connection to anything except the expected
/// in-memory test database. The parsed settings that identify the database are
/// compared, not the connection-string text, so key order and aliases do not matter.
/// </summary>
internal sealed class TestDatabaseGuard(string expectedDatabaseName) : DbConnectionInterceptor
{
    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        Verify(connection);
        return result;
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        Verify(connection);
        return ValueTask.FromResult(result);
    }

    private void Verify(DbConnection connection)
    {
        if (connection is not SqliteConnection)
            throw new UnexpectedTestDatabaseException("the provider is not SQLite");

        var actual = new SqliteConnectionStringBuilder(connection.ConnectionString);

        if (actual.Mode != SqliteOpenMode.Memory || actual.Cache != SqliteCacheMode.Shared)
            throw new UnexpectedTestDatabaseException("it is not a shared in-memory database");

        if (!string.Equals(actual.DataSource, expectedDatabaseName, StringComparison.Ordinal))
            throw new UnexpectedTestDatabaseException("it is not the database owned by this test factory");
    }
}

/// <summary>
/// The message carries only a fixed reason: never a server, database, user name,
/// password or connection string.
/// </summary>
internal sealed class UnexpectedTestDatabaseException(string reason)
    : InvalidOperationException($"Test database guard blocked a connection: {reason}.");

internal static class IsolatedTestHostExtensions
{
    /// <summary>
    /// Runs the application on <paramref name="database"/> and guards its DbContext.
    /// UseSetting values reach Program as command-line arguments. They are available
    /// before AddInfrastructure reads them and take precedence over user-secrets and
    /// environment variables; ConfigureAppConfiguration values arrive too late.
    /// </summary>
    public static void UseIsolatedTestDatabase(
        this IWebHostBuilder builder,
        IsolatedSqliteDatabase database)
    {
        builder.UseSetting("DatabaseProvider", "Sqlite");
        builder.UseSetting("ConnectionStrings:Quotes", database.ConnectionString);

        foreach (var (key, value) in AuthTestHelpers.JwtSettings)
            builder.UseSetting(key, value);

        foreach (var (key, value) in AuthTestHelpers.SeedUserSettings)
            builder.UseSetting(key, value);

        // Blank means "not configured": no Entra sign-in and no trace export.
        builder.UseSetting("Entra:TenantId", string.Empty);
        builder.UseSetting("Entra:Audience", string.Empty);
        builder.UseSetting("OpenTelemetry:Otlp:Endpoint", string.Empty);
        builder.UseSetting("OpenTelemetry:Otlp:Protocol", string.Empty);

        // Adds to the application's own AddDbContext registration, so the guard also
        // covers the migrations and seeding that Program runs at startup.
        builder.ConfigureTestServices(services =>
            services.AddDbContext<ApplicationDbContext>(options =>
                options.AddInterceptors(new TestDatabaseGuard(database.Name))));
    }
}
