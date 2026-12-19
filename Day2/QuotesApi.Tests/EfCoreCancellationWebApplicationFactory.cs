using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;

namespace QuotesApi.Tests;

/// <summary>
/// Hosts the real application (real endpoints, real repositories, real EF Core on SQLite)
/// with only one test-specific addition: a <see cref="BlockingReaderInterceptor"/>
/// registered on <see cref="ApplicationDbContext"/>. No repository is replaced.
/// </summary>
public sealed class EfCoreCancellationWebApplicationFactory
    : WebApplicationFactory<global::Program>
{
    private readonly string _connectionString =
        $"Data Source=EfCoreCancellationTest-{Guid.NewGuid()};Mode=Memory;Cache=Shared";

    private readonly SqliteConnection _keepAliveConnection;

    public BlockingReaderInterceptor ReaderInterceptor { get; } = new();

    public EfCoreCancellationWebApplicationFactory()
    {
        _keepAliveConnection = new SqliteConnection(_connectionString);
        _keepAliveConnection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((context, configuration) =>
        {
            configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Quotes"] = _connectionString
                });
        });

        builder.ConfigureTestServices(services =>
        {
            // Adds to (does not replace) the production UseSqlite configuration.
            services.ConfigureDbContext<ApplicationDbContext>(options =>
                options.AddInterceptors(ReaderInterceptor));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            _keepAliveConnection.Dispose();
        }
    }
}
