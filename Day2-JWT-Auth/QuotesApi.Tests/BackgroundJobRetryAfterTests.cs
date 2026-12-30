using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Abstractions.BackgroundJobs;
using QuotesApi.Auth;
using QuotesApi.BackgroundJobs;
using QuotesApi.Endpoints;
using QuotesApi.Infrastructure;
using QuotesApi.Middleware;

namespace QuotesApi.Tests;

/// <summary>Calls the real endpoint in memory, without a database.</summary>
public sealed class BackgroundJobRetryAfterTests
{
    private const string RetryAfterKey = "BackgroundJobs:RetryAfterSeconds";

    [Fact]
    public async Task QueueUnavailable_RetryAfterFollowsValidReloadsAndSurvivesInvalidOnes()
    {
        await using var app = CreateApplication();
        await app.StartAsync();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", AuthTestHelpers.CreateTokenWithScopes(ApiPolicies.QuotesWriteScope));

        await AssertUnavailableAsync(client, expectedSeconds: 5);

        foreach (var (value, expectedSeconds) in new[] { ("10", 10), ("0", 10), ("abc", 10), ("20", 20) })
        {
            app.Configuration[RetryAfterKey] = value;
            ((IConfigurationRoot)app.Configuration).Reload();

            await AssertUnavailableAsync(client, expectedSeconds);
        }
    }

    private static async Task AssertUnavailableAsync(HttpClient client, int expectedSeconds)
    {
        using var response = await client.PostAsync("/api/background-jobs/quote-report", content: null);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), response.Headers.RetryAfter?.Delta);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Background queue unavailable.", body.RootElement.GetProperty("title").GetString());
    }

    private static WebApplication CreateApplication()
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(AuthTestHelpers.JwtSettings);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Entra:TenantId"] = string.Empty,
            ["Entra:Audience"] = string.Empty,
            [RetryAfterKey] = "5"
        });

        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.AddJwtAuthentication();
        builder.AddBackgroundJobs();

        // Refuses every job, like a full queue.
        var queue = new BackgroundTaskQueue();
        queue.CompleteAdding();
        builder.Services.RemoveAll<IBackgroundTaskQueue>();
        builder.Services.AddSingleton<IBackgroundTaskQueue>(queue);

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapBackgroundJobEndpoints();
        return app;
    }
}
