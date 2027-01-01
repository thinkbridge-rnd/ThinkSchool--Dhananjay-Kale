using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuotesApi.Abstractions;
using QuotesApi.Abstractions.BackgroundJobs;
using QuotesApi.BackgroundJobs;
using QuotesApi.Infrastructure;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Tests.Logging;
using Serilog;
using Serilog.Events;

namespace QuotesApi.Tests.Resilience;

/// <summary>
/// Runs the real background worker and quote report job with the registrations and resilience
/// settings of the application. Only the repository is a fake, so no database is needed.
/// Every job takes its real five seconds.
/// </summary>
public sealed class QuoteReportWorkerTests : IAsyncLifetime
{
    private const int QuoteCount = 7;

    private readonly InMemoryLogSink _logs = new();
    private StubReportServer _server = null!;
    private WebApplication? _app;

    public async Task InitializeAsync() => _server = await StubReportServer.StartAsync();

    public async Task DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        await _server.DisposeAsync();
    }

    [Fact]
    public async Task Job_DeliversItsReport_AndCompletes()
    {
        await StartAppAsync(_server.BaseAddress.ToString());

        var jobId = Enqueue();
        var outcome = await WaitForOutcomeAsync(jobId);

        Assert.EndsWith("completed", outcome.MessageTemplate.Text, StringComparison.Ordinal);
        var call = Assert.Single(_server.Calls);
        Assert.Equal("PUT", call.Method);
        Assert.Equal($"/reports/{jobId}", call.Path);
        Assert.Equal($$"""{"jobId":"{{jobId}}","quoteCount":{{QuoteCount}}}""", call.Body);
    }

    [Fact]
    public async Task FailedDelivery_IsRetriedAndLogged_AndTheWorkerContinuesWithTheNextJob()
    {
        await StartAppAsync(_server.BaseAddress.ToString());
        var failingPath = string.Empty;
        _server.Respond = (call, context) =>
        {
            if (call.Path != failingPath)
            {
                return _server.StoreAndAcceptAsync(call, context);
            }

            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return Task.CompletedTask;
        };

        // The path is known long before the job's five seconds are over.
        var failingJob = Enqueue();
        failingPath = $"/reports/{failingJob}";
        var nextJob = Enqueue();

        var failure = await WaitForOutcomeAsync(failingJob);
        var success = await WaitForOutcomeAsync(nextJob);

        Assert.EndsWith("failed", failure.MessageTemplate.Text, StringComparison.Ordinal);
        Assert.Equal(LogEventLevel.Error, failure.Level);
        Assert.IsType<HttpRequestException>(failure.Exception);
        Assert.EndsWith("completed", success.MessageTemplate.Text, StringComparison.Ordinal);

        // One attempt and three retries for the first job, then the next job's only attempt.
        var nextPath = $"/reports/{nextJob}";
        Assert.Equal(
            [failingPath, failingPath, failingPath, failingPath, nextPath],
            _server.Calls.Select(call => call.Path));
        Assert.Equal(nextPath, Assert.Single(_server.Reports).Key);
    }

    [Fact]
    public async Task Shutdown_DuringADelivery_CancelsTheJobWithoutARetry()
    {
        _server.Respond = (_, context) => StubReportServer.HangAsync(context);
        var app = await StartAppAsync(_server.BaseAddress.ToString());

        var jobId = Enqueue();
        await _server.WaitForCallsAsync(1);
        await app.StopAsync();

        var outcome = await WaitForOutcomeAsync(jobId);
        Assert.EndsWith(
            "cancelled by application shutdown", outcome.MessageTemplate.Text, StringComparison.Ordinal);
        Assert.Single(_server.Calls);
    }

    [Fact]
    public async Task BlankBaseUrl_JobCompletesWithTheDisabledPublisher()
    {
        var app = await StartAppAsync(baseUrl: string.Empty);

        var outcome = await WaitForOutcomeAsync(Enqueue());

        Assert.EndsWith("completed", outcome.MessageTemplate.Text, StringComparison.Ordinal);
        var publisher = Assert.Single(app.Services.GetServices<IQuoteReportPublisher>());
        Assert.IsType<DisabledQuoteReportPublisher>(publisher);
        Assert.Null(app.Services.GetService<IHttpClientFactory>());
    }

    private async Task<WebApplication> StartAppAsync(string baseUrl)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Host.UseDefaultServiceProvider(options => options.ValidateScopes = true);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["BackgroundJobs:RetryAfterSeconds"] = "5",
            ["QuoteReportDelivery:BaseUrl"] = baseUrl
        });
        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog(
            new LoggerConfiguration().WriteTo.Sink(_logs).CreateLogger(), dispose: true);

        builder.AddBackgroundJobs();
        builder.Services.AddScoped<IQuoteRepository, FixedCountQuoteRepository>();

        _app = builder.Build();
        await _app.StartAsync();
        return _app;
    }

    private Guid Enqueue()
    {
        var workItem = new BackgroundWorkItem(Guid.NewGuid(), IQuoteReportJob.JobType, "test-correlation");
        Assert.True(_app!.Services.GetRequiredService<IBackgroundTaskQueue>().TryEnqueue(workItem));
        return workItem.JobId;
    }

    /// <summary>Waits for the worker's last log event about a job: completed, failed or cancelled.</summary>
    private async Task<LogEvent> WaitForOutcomeAsync(Guid jobId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var outcome = _logs.Events.FirstOrDefault(logEvent =>
                InMemoryLogSink.SourceContext(logEvent) == typeof(QueuedBackgroundService).FullName
                && InMemoryLogSink.GetString(logEvent, "JobId") == jobId.ToString()
                && !logEvent.MessageTemplate.Text.EndsWith("started", StringComparison.Ordinal));
            if (outcome is not null)
            {
                return outcome;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException($"Job {jobId} did not finish.");
    }

    private sealed class FixedCountQuoteRepository : IQuoteRepository
    {
        public Task<(IReadOnlyList<Quote> Items, int TotalCount)> GetPageAsync(
            int page, int size, CancellationToken cancellationToken) =>
            Task.FromResult<(IReadOnlyList<Quote>, int)>(([], QuoteCount));

        public Task<Quote?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Quote> CreateAsync(Quote quote, string correlationId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Quote>?> UpdateAuthorAsync(int id, string author, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
