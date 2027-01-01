
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Quotes.Tests.Integration.Support;
using QuotesApi.Abstractions;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Quotes.Tests.Integration;

/// <summary>
/// Boots the real QuotesApi (Program) against a dedicated SQL Server
/// database supplied by Testcontainers.
///
/// The production SQL Server configuration and migrations are used.
/// A connection guard on ApplicationDbContext blocks any other database before
/// startup migrations and seeding; CreateHost verifies the result again.
///
/// Only IClock is replaced, and Entra sign-in and trace export are not
/// configured. Authentication, authorization, middleware,
/// endpoints, migrations and database behaviour remain real.
/// </summary>
public sealed class IntegrationWebApplicationFactory
    : WebApplicationFactory<global::Program>
{
    public const string TestEmail = "tester@example.com";
    public const string TestPassword = "Correct-Horse-Battery-Staple-1";

    public const string JwtIssuer = "QuotesApi.Tests";
    public const string JwtAudience = "QuotesApi.Tests";
    public const string JwtKey =
        "test-only-signing-key-that-is-at-least-256-bits-long";

    private readonly string _sqlServerConnectionString;
    private readonly SqlServerTestDatabaseGuard _databaseGuard;

    public FakeClock Clock { get; } = new();

    public IntegrationWebApplicationFactory(string sqlServerConnectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sqlServerConnectionString);
        _sqlServerConnectionString = sqlServerConnectionString;
        _databaseGuard = new SqlServerTestDatabaseGuard(sqlServerConnectionString);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // UseSetting values are visible to Program before it configures
        // the production database provider.
        builder.UseSetting("DatabaseProvider", "SqlServer");
        builder.UseSetting("ConnectionStrings:Quotes", _sqlServerConnectionString);

        // Blank means "not configured", whatever user-secrets or environment
        // variables contain: no Entra sign-in and no trace export.
        builder.UseSetting("Entra:TenantId", string.Empty);
        builder.UseSetting("Entra:Audience", string.Empty);
        builder.UseSetting("OpenTelemetry:Otlp:Endpoint", string.Empty);
        builder.UseSetting("OpenTelemetry:Otlp:Protocol", string.Empty);
        builder.UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", string.Empty);
        builder.UseSetting("OTEL_EXPORTER_OTLP_PROTOCOL", string.Empty);

        // Never connect to Azure Key Vault, even when a test runs as Production.
        builder.UseSetting("KeyVault:VaultUri", string.Empty);

        // Never use a developer's Redis: pages are cached in memory only.
        builder.UseSetting("ConnectionStrings:Redis", string.Empty);

        // Never connect to Azure Service Bus, even if user-secrets enable it.
        builder.UseSetting("ServiceBus:Enabled", "false");

        // Never deliver quote reports to a real receiver, even if user-secrets configure one.
        builder.UseSetting("QuoteReportDelivery:BaseUrl", string.Empty);

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Quotes"] = _sqlServerConnectionString,
                ["DatabaseProvider"] = "SqlServer",
                ["Jwt:Issuer"] = JwtIssuer,
                ["Jwt:Audience"] = JwtAudience,
                ["Jwt:Key"] = JwtKey,
                ["Jwt:AccessTokenLifetime"] = "00:15:00",
                ["SeedUser:Email"] = TestEmail,
                ["SeedUser:Password"] = TestPassword,
                ["Serilog:MinimumLevel:Override:Microsoft.EntityFrameworkCore.Database.Command"] = "Warning",
                ["Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command"] = "Warning"
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            // Adds to the application's own AddDbContext registration, so the
            // guard is active before Program migrates and seeds the database.
            services.AddDbContext<ApplicationDbContext>(options =>
                options.AddInterceptors(_databaseGuard));
        });
    }

    /// <summary>
    /// Refuses to hand out a host that is not running on the requested
    /// SQL Server database.
    /// </summary>
    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);

        using var scope = host.Services.CreateScope();
        var database = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>()
            .Database;

        var expected = new SqlConnectionStringBuilder(
            _sqlServerConnectionString).InitialCatalog;

        if (database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            database.GetDbConnection().Database != expected)
        {
            host.Dispose();

            throw new InvalidOperationException(
                $"Expected SQL Server database '{expected}', but the app uses " +
                $"{database.ProviderName} '{database.GetDbConnection().Database}'.");
        }

        return host;
    }

    /// <summary>
    /// Runs an action with a fresh DbContext from the application's container.
    /// </summary>
    public async Task<T> WithDbContextAsync<T>(
        Func<ApplicationDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        return await action(dbContext);
    }

    public Task WithDbContextAsync(
        Func<ApplicationDbContext, Task> action) =>
        WithDbContextAsync(async dbContext =>
        {
            await action(dbContext);
            return true;
        });

        /// <summary>
        /// Creates a user using the production BCrypt password hashing format.
        /// </summary>
        public Task<int> CreateUserAsync(string email, string password) =>
            WithDbContextAsync(async dbContext =>
            {
                var user = new User(
                    email,
                    BCrypt.Net.BCrypt.HashPassword(password));

                dbContext.Users.Add(user);
                await dbContext.SaveChangesAsync();

                return user.Id;
            });

    /// <summary>
    /// Creates a client authenticated through the real login endpoint
    /// and returns the authenticated user's database ID.
    /// </summary>
    public async Task<(HttpClient Client, int UserId)> CreateAuthenticatedClientAsync(
        string email = TestEmail,
        string password = TestPassword)
    {
        var client = CreateClient();

        try
        {
            using var response = await client.PostAsJsonAsync(
                "/api/auth/login",
                new
                {
                    email,
                    password
                });

            response.EnsureSuccessStatusCode();

            using var body = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            var accessToken = body.RootElement
                .GetProperty("access_token")
                .GetString();

            if (string.IsNullOrWhiteSpace(accessToken))
            {
                throw new InvalidOperationException(
                    "The login endpoint did not return an access token.");
            }

            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", accessToken);

            var userId = await WithDbContextAsync(dbContext =>
                dbContext.Users
                    .Where(user => user.Email == email)
                    .Select(user => user.Id)
                    .SingleAsync());

            return (client, userId);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public JwtOptions JwtOptions =>
        Services.GetRequiredService<IOptions<JwtOptions>>().Value;
}
