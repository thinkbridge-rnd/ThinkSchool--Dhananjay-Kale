using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Quotes.Tests.Integration.Support;
using QuotesApi.BackgroundJobs;
using QuotesApi.Contracts;
using QuotesApi.Tests.Logging;
using QuotesApi.Tests.Resilience;
using Serilog.Core;
using Serilog.Events;

namespace Quotes.Tests.Integration;

/// <summary>
/// The whole path of a quote report: API, queue, background worker, SQL Server, resilience
/// pipeline and a local receiver. Nothing in the application is replaced except the clock.
/// </summary>
[Collection("SQL Server collection")]
public sealed class QuoteReportDeliveryIntegrationTests(MsSqlContainerFixture fixture)
{
    [Fact]
    public async Task QueueQuoteReport_WithReceiver_DeliversTheQuoteCountExactlyOnce()
    {
        var logs = new InMemoryLogSink();

        // Disposed in reverse order, also when the test fails: the app stops before its
        // database is dropped and before the receiver goes away.
        await using var receiver = await StubReportServer.StartAsync();
        await using var database = await SqlServerTestDatabase.CreateAsync(fixture);
        await using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        await using var app = factory.WithWebHostBuilder(builder =>
        {
            // Replaces the blank URL of the factory. Program reads it while it registers services.
            builder.UseSetting("QuoteReportDelivery:BaseUrl", receiver.BaseAddress.ToString());
            builder.ConfigureTestServices(services => services.AddSingleton<ILogEventSink>(logs));
        });
        using var client = app.CreateClient();
        var tokens = await client.LoginAsync();
        client.UseBearer(tokens.AccessToken);
        await client.CreateQuoteAsync();
        await client.CreateQuoteAsync();

        using var response = await client.PostAsync("/api/background-jobs/quote-report", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = (await response.Content.ReadFromJsonAsync<BackgroundJobAcceptedResponse>())!;

        // The worker logs this after the delivery, so no more calls can follow.
        var outcome = await WaitForOutcomeAsync(logs, job.JobId);
        Assert.True(
            outcome.MessageTemplate.Text.EndsWith("completed", StringComparison.Ordinal),
            $"{outcome.RenderMessage()} {outcome.Exception}");

        // Polly logs every attempt, so this proves that the pipeline ran and did not retry.
        var attempt = Assert.Single(logs.Events, logEvent =>
            InMemoryLogSink.GetString(logEvent, "PipelineName") == "QuoteReportDelivery-standard"
            && logEvent.Properties.ContainsKey("Attempt"));
        Assert.Equal("0", InMemoryLogSink.GetString(attempt, "Attempt"));
        var call = Assert.Single(receiver.Calls);
        Assert.Equal("PUT", call.Method);
        Assert.Equal($"/reports/{job.JobId}", call.Path);
        using var report = JsonDocument.Parse(call.Body);
        Assert.Equal(job.JobId, report.RootElement.GetProperty("jobId").GetGuid());
        Assert.Equal(2, report.RootElement.GetProperty("quoteCount").GetInt32());
        Assert.Equal(call.Path, Assert.Single(receiver.Reports).Key);
    }

    /// <summary>Waits for the worker's last log event about the job: completed, failed or cancelled.</summary>
    private static async Task<LogEvent> WaitForOutcomeAsync(InMemoryLogSink logs, Guid jobId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var outcome = logs.Events.FirstOrDefault(logEvent =>
                InMemoryLogSink.SourceContext(logEvent) == typeof(QueuedBackgroundService).FullName
                && InMemoryLogSink.GetString(logEvent, "JobId") == jobId.ToString()
                && !logEvent.MessageTemplate.Text.EndsWith("started", StringComparison.Ordinal));
            if (outcome is not null)
            {
                return outcome;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"Job {jobId} did not finish.");
    }
}
