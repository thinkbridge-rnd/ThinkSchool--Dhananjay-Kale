using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Infrastructure;
using QuotesApi.Tests.Tracing;

namespace QuotesApi.Tests;

[Collection("SQL Server collection")]
public sealed class HealthEndpointTests(MsSqlContainerFixture sqlServer)
{
    [Theory]
    [InlineData(HealthCheckExtensions.LivePath)]
    [InlineData(HealthCheckExtensions.ReadyPath)]
    public async Task HealthEndpoint_WithMigratedDatabaseAndNoToken_IsHealthy(string path)
    {
        using var factory = new CustomWebApplicationFactory(sqlServer);
        using var client = factory.CreateClient();

        await HealthAssert.RespondsAsync(client, path, HttpStatusCode.OK, "Healthy");
    }

    [Fact]
    public async Task BasicHealth_WithNoToken_ReturnsStatusAndServiceAsJson()
    {
        using var factory = new CustomWebApplicationFactory(sqlServer);
        using var client = factory.CreateClient();
        Assert.Null(client.DefaultRequestHeaders.Authorization);

        using var response = await client.GetAsync(HealthCheckExtensions.BasicPath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HealthAssert.BasicBody, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ready_WithPendingMigrations_IsUnhealthyUntilTheyAreApplied()
    {
        using var database = new IsolatedSqlServerDatabase(sqlServer);
        using var baseFactory = new WebApplicationFactory<global::Program>();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseIsolatedTestDatabase(database);
            builder.UseEnvironment("Production"); // no seeding, which needs the tables
            builder.UseSetting("Database:ApplyMigrationsOnStartup", "false");
        });
        using var client = factory.CreateClient();

        await HealthAssert.RespondsAsync(
            client, HealthCheckExtensions.ReadyPath, HttpStatusCode.ServiceUnavailable, "Unhealthy");
        await HealthAssert.RespondsAsync(client, HealthCheckExtensions.LivePath, HttpStatusCode.OK, "Healthy");

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();
        }

        await HealthAssert.RespondsAsync(client, HealthCheckExtensions.ReadyPath, HttpStatusCode.OK, "Healthy");
    }

    [Fact]
    public async Task HealthRequests_AreNotTraced_ButApiRequestsAre()
    {
        using var host = new TracingTestHost(sqlServer);
        using var client = host.Factory.CreateClient();
        var startupSpans = host.Processor.Spans.Count; // migrations and seeding

        (await client.GetAsync(HealthCheckExtensions.BasicPath)).EnsureSuccessStatusCode();
        (await client.GetAsync(HealthCheckExtensions.LivePath)).EnsureSuccessStatusCode();
        (await client.GetAsync(HealthCheckExtensions.ReadyPath)).EnsureSuccessStatusCode();
        (await client.GetAsync("/api/quotes")).EnsureSuccessStatusCode();

        // The API request ran last, so any span of a health request is already recorded.
        var server = await host.WaitForServerSpanAsync("GET", "/api/quotes");
        Assert.All(
            host.Processor.Spans.Skip(startupSpans),
            span => Assert.Equal(server.TraceId, span.TraceId)); // includes the SQL of the ready check
    }
}

/// <summary>Needs no Docker: nothing listens at the configured database address.</summary>
public sealed class HealthEndpointDatabaseOutageTests
{
    [Fact]
    public async Task DatabaseOutage_FailsReadyOnly()
    {
        using var baseFactory = new WebApplicationFactory<global::Program>();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Database:ApplyMigrationsOnStartup", "false");
            builder.UseSetting("DatabaseProvider", "SqlServer");
            builder.UseSetting(
                "ConnectionStrings:Quotes",
                "Server=tcp:127.0.0.1,1;Database=None;User Id=none;Password=none;Connect Timeout=1;" +
                "ConnectRetryCount=0;TrustServerCertificate=True");
            builder.UseSetting("ConnectionStrings:Redis", string.Empty);
            builder.UseSetting("KeyVault:VaultUri", string.Empty);
            builder.UseSetting("ServiceBus:Enabled", "false");
            builder.UseSetting("OpenTelemetry:Otlp:Endpoint", string.Empty);
            foreach (var (key, value) in AuthTestHelpers.JwtSettings)
                builder.UseSetting(key, value);
        });
        using var client = factory.CreateClient();

        await HealthAssert.RespondsAsync(
            client, HealthCheckExtensions.BasicPath, HttpStatusCode.OK, HealthAssert.BasicBody);
        await HealthAssert.RespondsAsync(client, HealthCheckExtensions.LivePath, HttpStatusCode.OK, "Healthy");
        await HealthAssert.RespondsAsync(
            client, HealthCheckExtensions.ReadyPath, HttpStatusCode.ServiceUnavailable, "Unhealthy");
    }
}

internal static class HealthAssert
{
    public const string BasicBody = """{"status":"Healthy","service":"QuotesApi"}""";

    /// <summary>The exact body also proves that no failure details are returned.</summary>
    public static async Task RespondsAsync(HttpClient client, string path, HttpStatusCode status, string body)
    {
        using var response = await client.GetAsync(path);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(body, await response.Content.ReadAsStringAsync());
    }
}
