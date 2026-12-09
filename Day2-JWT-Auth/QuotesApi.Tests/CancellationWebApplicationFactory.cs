
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Repositories;

namespace QuotesApi.Tests;

public sealed class CancellationWebApplicationFactory
    : WebApplicationFactory<global::Program>
{
    private readonly string _connectionString =
        $"Data Source=CancellationTest-{Guid.NewGuid()};Mode=Memory;Cache=Shared";

    private readonly SqliteConnection _keepAliveConnection;

    public CancellationTestCollectionRepository Repository { get; }

    public CancellationWebApplicationFactory(CancellationPoint cancellationPoint)
    {
        Repository = new CancellationTestCollectionRepository(cancellationPoint);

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
            configuration.AddInMemoryCollection(AuthTestHelpers.JwtSettings);
            configuration.AddInMemoryCollection(AuthTestHelpers.SeedUserSettings);
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ICollectionRepository>();
            services.AddSingleton<ICollectionRepository>(Repository);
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
