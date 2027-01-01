using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;

namespace QuotesApi.Tests;

/// <summary>
/// Synchronous owner of one <see cref="SqlServerTestDatabase"/>, for factories and
/// hosts that are created in constructors and disposed with <c>using</c>. The
/// container, database creation and guard are those of Quotes.Tests.Integration.
/// </summary>
internal sealed class IsolatedSqlServerDatabase : IDisposable
{
    private readonly SqlServerTestDatabase _database;
    private bool _disposed;

    public IsolatedSqlServerDatabase(MsSqlContainerFixture sqlServer)
    {
        // Task.Run: no xUnit synchronization context, so blocking cannot deadlock.
        _database = Task.Run(() => SqlServerTestDatabase.CreateAsync(sqlServer))
            .GetAwaiter().GetResult();
    }

    public string Name => _database.Name;

    public string ConnectionString => _database.ConnectionString;

    /// <summary>Drops the database. Dispose the host that uses it first.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Task.Run(async () => await _database.DisposeAsync()).GetAwaiter().GetResult();
    }
}

internal static class IsolatedSqlServerHostExtensions
{
    /// <summary>
    /// Runs the application on <paramref name="database"/> and guards its DbContext.
    /// UseSetting values reach Program as command-line arguments. They are available
    /// before AddInfrastructure reads them and take precedence over user-secrets and
    /// environment variables; ConfigureAppConfiguration values arrive too late.
    /// </summary>
    public static void UseIsolatedTestDatabase(
        this IWebHostBuilder builder,
        IsolatedSqlServerDatabase database)
    {
        builder.UseSetting("DatabaseProvider", "SqlServer");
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

        // Never connect to Azure Key Vault, even when a test runs as Production.
        builder.UseSetting("KeyVault:VaultUri", string.Empty);

        // Never use a developer's Redis: pages are cached in memory only.
        builder.UseSetting("ConnectionStrings:Redis", string.Empty);

        // Never connect to Azure Service Bus, even if user-secrets enable it.
        builder.UseSetting("ServiceBus:Enabled", "false");

        // Never deliver quote reports to a real receiver, even if user-secrets configure one.
        builder.UseSetting("QuoteReportDelivery:BaseUrl", string.Empty);

        // Adds to the application's own AddDbContext registration, so the guard also
        // covers the migrations and seeding that Program runs at startup.
        builder.ConfigureTestServices(services =>
            services.AddDbContext<ApplicationDbContext>(options =>
                options.AddInterceptors(new SqlServerTestDatabaseGuard(database.ConnectionString))));
    }
}
