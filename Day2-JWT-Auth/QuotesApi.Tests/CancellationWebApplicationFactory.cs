
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Repositories;

namespace QuotesApi.Tests;

public sealed class CancellationWebApplicationFactory
    : WebApplicationFactory<global::Program>
{
    private readonly IsolatedSqlServerDatabase _database;

    public CancellationTestCollectionRepository Repository { get; }

    public CancellationWebApplicationFactory(
        MsSqlContainerFixture sqlServer,
        CancellationPoint cancellationPoint)
    {
        _database = new IsolatedSqlServerDatabase(sqlServer);
        Repository = new CancellationTestCollectionRepository(cancellationPoint);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseIsolatedTestDatabase(_database);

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
            _database.Dispose();
        }
    }
}
