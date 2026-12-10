// using Microsoft.AspNetCore.Hosting;
// using Microsoft.AspNetCore.Mvc.Testing;
// using Microsoft.AspNetCore.TestHost;
// using Microsoft.Extensions.Configuration;
// using Microsoft.Extensions.DependencyInjection;
// using Microsoft.Extensions.DependencyInjection.Extensions;
// using QuotesApi.Abstractions;

// namespace Quotes.Tests.Integration;

// public sealed class IntegrationWebApplicationFactory
//     : WebApplicationFactory<global::Program>
// {
//     private readonly string _connectionString =
//         $"Data Source=QuotesIntegration-{Guid.NewGuid()};Mode=Memory;Cache=Shared";

//     private readonly Microsoft.Data.Sqlite.SqliteConnection _keepAliveConnection;

//     public FakeClock Clock { get; } = new();

//     public const string TestEmail = "tester@example.com";
//     public const string TestPassword = "Correct-Horse-Battery-Staple-1";

//     private const string JwtKey =
//         "test-only-signing-key-that-is-at-least-256-bits-long";

//     public IntegrationWebApplicationFactory()
//     {
//         _keepAliveConnection =
//             new Microsoft.Data.Sqlite.SqliteConnection(_connectionString);

//         _keepAliveConnection.Open();
//     }

//     protected override void ConfigureWebHost(IWebHostBuilder builder)
//     {
//         builder.ConfigureAppConfiguration((context, configuration) =>
//         {
//             configuration.AddInMemoryCollection(new Dictionary<string, string?>
//             {
//                 ["ConnectionStrings:Quotes"] = _connectionString,
//                 ["Jwt:Issuer"] = "QuotesApi.Tests",
//                 ["Jwt:Audience"] = "QuotesApi.Tests",
//                 ["Jwt:Key"] = JwtKey,
//                 ["Jwt:AccessTokenMinutes"] = "15",
//                 ["SeedUser:Email"] = TestEmail,
//                 ["SeedUser:Password"] = TestPassword
//             });
//         });

//         builder.ConfigureTestServices(services =>
//         {
//             services.RemoveAll<IClock>();
//             services.AddSingleton<IClock>(Clock);
//         });
//     }

//     protected override void Dispose(bool disposing)
//     {
//         base.Dispose(disposing);

//         if (disposing)
//         {
//             _keepAliveConnection.Dispose();
//         }
//     }
// }



using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Abstractions;

namespace Quotes.Tests.Integration;

public sealed class IntegrationWebApplicationFactory
    : WebApplicationFactory<global::Program>
{
    private readonly string _connectionString;
    private readonly bool _useSqlServer;
    private readonly SqliteConnection? _keepAliveConnection;

    public FakeClock Clock { get; } = new();

    public const string TestEmail = "tester@example.com";
    public const string TestPassword = "Correct-Horse-Battery-Staple-1";

    private const string JwtKey =
        "test-only-signing-key-that-is-at-least-256-bits-long";

    // Keep the existing SQLite test setup working.
    public IntegrationWebApplicationFactory()
    {
        _connectionString =
            $"Data Source=QuotesIntegration-{Guid.NewGuid()};Mode=Memory;Cache=Shared";

        _keepAliveConnection = new SqliteConnection(_connectionString);
        _keepAliveConnection.Open();
    }

    // Use this constructor for SQL Server tests.
    public IntegrationWebApplicationFactory(string sqlServerConnectionString)
    {
        _connectionString = sqlServerConnectionString;
        _useSqlServer = true;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((context, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Quotes"] = _connectionString,
                ["DatabaseProvider"] = _useSqlServer ? "SqlServer" : "Sqlite",
                ["Jwt:Issuer"] = "QuotesApi.Tests",
                ["Jwt:Audience"] = "QuotesApi.Tests",
                ["Jwt:Key"] = JwtKey,
                ["Jwt:AccessTokenMinutes"] = "15",
                ["SeedUser:Email"] = TestEmail,
                ["SeedUser:Password"] = TestPassword
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            _keepAliveConnection?.Dispose();
        }
    }
}
