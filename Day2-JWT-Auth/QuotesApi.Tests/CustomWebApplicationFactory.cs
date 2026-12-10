
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Abstractions;
using QuotesApi.Data;

namespace QuotesApi.Tests;

public sealed class CustomWebApplicationFactory
    : WebApplicationFactory<global::Program>
{
    private readonly string _connectionString =
        $"Data Source=QuotesTest-{Guid.NewGuid()};Mode=Memory;Cache=Shared";

    private readonly SqliteConnection _keepAliveConnection;

    public FakeClock Clock { get; } =
        new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));

    public DbCommandInterceptor? CommandInterceptor { get; set; }

    public CustomWebApplicationFactory()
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
            configuration.AddInMemoryCollection(AuthTestHelpers.JwtSettings);
            configuration.AddInMemoryCollection(AuthTestHelpers.SeedUserSettings);
        });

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
            _keepAliveConnection.Dispose();
        }
    }
}
