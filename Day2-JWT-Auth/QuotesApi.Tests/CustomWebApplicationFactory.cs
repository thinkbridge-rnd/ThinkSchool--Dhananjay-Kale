
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Abstractions;
using QuotesApi.Data;

namespace QuotesApi.Tests;

public sealed class CustomWebApplicationFactory(MsSqlContainerFixture sqlServer)
    : WebApplicationFactory<global::Program>
{
    private readonly IsolatedSqlServerDatabase _database = new(sqlServer);

    public FakeClock Clock { get; } =
        new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));

    public DbCommandInterceptor? CommandInterceptor { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseIsolatedTestDatabase(_database);

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            var commandInterceptor = CommandInterceptor;
            if (commandInterceptor is not null)
            {
                services.AddDbContext<ApplicationDbContext>(
                    options => options.AddInterceptors(commandInterceptor));
            }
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
