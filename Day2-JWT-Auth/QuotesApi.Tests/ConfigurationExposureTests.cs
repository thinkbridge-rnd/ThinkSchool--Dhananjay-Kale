using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Endpoints;
using QuotesApi.Infrastructure;

namespace QuotesApi.Tests;

/// <summary>
/// Calls every mapped endpoint without a token and looks for configuration values in the
/// responses. The database is unreachable, so endpoints that use it return their real
/// error response. No Docker is needed.
/// </summary>
public sealed class ConfigurationExposureTests
{
    private static readonly Dictionary<string, string?> SensitiveSettings = new()
    {
        ["Jwt:Key"] = "canary-signing-key-that-is-longer-than-32-bytes",
        ["Jwt:Issuer"] = "canary-issuer",
        ["Jwt:Audience"] = "canary-audience",
        ["SeedUser:Email"] = "canary-seed-user@example.com",
        ["SeedUser:Password"] = "canary-seed-password",
        ["Entra:TenantId"] = "canary-tenant",
        ["Entra:Audience"] = "canary-entra-audience",
        ["KeyVault:VaultUri"] = "https://canary-vault.invalid/",
        ["ServiceBus:FullyQualifiedNamespace"] = "canary-namespace.invalid",
        // Nothing listens on this port.
        ["ConnectionStrings:Quotes"] =
            "Server=tcp:127.0.0.1,1;Database=canary-database;User Id=canary-db-user;Password=canary-db-password;" +
            "Connect Timeout=1;ConnectRetryCount=0;TrustServerCertificate=True"
    };

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task AnonymousRequests_ToEveryEndpoint_NeverReturnConfigurationValues(string environment)
    {
        await using var app = CreateApplication(environment);
        await app.StartAsync();
        using var client = app.GetTestClient();
        var endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToList();
        Assert.NotEmpty(endpoints);

        var statusCodes = new List<int>();
        foreach (var endpoint in endpoints)
        {
            var url = "/" + string.Join('/', endpoint.RoutePattern.PathSegments.Select(segment =>
                string.Concat(segment.Parts.Select(part => part switch
                {
                    RoutePatternLiteralPart literal => literal.Content,
                    RoutePatternSeparatorPart separator => separator.Content,
                    _ => "1"
                }))));

            foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), url);
                if (method is "POST" or "PUT")
                {
                    request.Content = JsonContent.Create(new
                    {
                        email = "someone@example.com",
                        password = "wrong-password",
                        refreshToken = "unknown-token"
                    });
                }

                using var response = await client.SendAsync(request);
                statusCodes.Add((int)response.StatusCode);

                // Every sensitive value above contains "canary".
                var everything = $"{response.Headers}{response.Content.Headers}{await response.Content.ReadAsStringAsync()}";
                Assert.False(
                    everything.Contains("canary", StringComparison.OrdinalIgnoreCase),
                    $"{method} {url} returned a configuration value in {environment}.");
            }
        }

        // Both kinds of response were really checked: rejected requests and database failures.
        Assert.Contains(401, statusCodes);
        Assert.Contains(500, statusCodes);
    }

    // The services, middleware and endpoints of Program, without its migrations, seeding
    // and OpenAPI document, whose source generator works only in the web project.
    private static WebApplication CreateApplication(string environment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(SensitiveSettings);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DatabaseProvider"] = "SqlServer",
            ["ConnectionStrings:Redis"] = string.Empty,
            ["ServiceBus:Enabled"] = "false",
            ["OpenTelemetry:Otlp:Endpoint"] = string.Empty,
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = string.Empty
        });

        builder.AddInfrastructure();
        builder.AddQuotePageCaching();
        builder.AddJwtAuthentication();
        builder.AddSerilogLogging();
        builder.AddOpenTelemetryTracing();
        builder.AddSqlCommandCounter();
        builder.AddBackgroundJobs();
        builder.AddServiceBusMessaging();
        builder.AddApiHealthChecks();

        var app = builder.Build();
        app.UseCorrelatedRequestLogging();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapAuthEndpoints();
        app.MapQuoteEndpoints();
        app.MapCollectionEndpoints();
        app.MapBackgroundJobEndpoints();
        app.MapMessagingEndpoints();
        app.MapHealthEndpoints();
        return app;
    }
}
