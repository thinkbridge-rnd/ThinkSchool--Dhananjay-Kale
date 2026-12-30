using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Quotes.Tests.Integration.Support;
using QuotesApi.Abstractions;
using QuotesApi.Abstractions.BackgroundJobs;
using QuotesApi.Auth;
using QuotesApi.BackgroundJobs;
using QuotesApi.Contracts;
using Serilog.Core;
using Serilog.Events;

namespace Quotes.Tests.Integration;

/// <summary>
/// POST /api/background-jobs/quote-report through the real host, worker and
/// authorization. Most tests replace the slow job with one that waits for a
/// signal; the last one runs the production job against SQL Server.
/// </summary>
[Collection("SQL Server collection")]
public sealed class BackgroundJobEndpointsIntegrationTests : IAsyncLifetime
{
    private const string Url = "/api/background-jobs/quote-report";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly MsSqlContainerFixture _fixture;
    private SqlServerTestDatabase? _database;
    private IntegrationWebApplicationFactory? _factory;

    public BackgroundJobEndpointsIntegrationTests(MsSqlContainerFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _database = await SqlServerTestDatabase.CreateAsync(_fixture);

        _factory = new IntegrationWebApplicationFactory(
            _database.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        _factory?.Dispose();

        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    [Fact]
    public async Task QueueQuoteReport_WhileJobIsBlocked_Returns202_ThenJobCompletes()
    {
        var job = new BlockingJob();
        await using var app = CreateApp(job);
        using var client = await SignInAsync(app);

        // The response arrives although the job cannot finish yet.
        var response = await client.PostAsync(Url, content: null).WaitAsync(Timeout);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<BackgroundJobAcceptedResponse>();
        Assert.NotNull(body);
        Assert.NotEqual(Guid.Empty, body.JobId);
        Assert.Equal("Queued", body.Status);

        var started = await job.Started.Task.WaitAsync(Timeout);
        Assert.Equal(body.JobId, started.JobId);
        Assert.False(job.Completed.Task.IsCompleted);

        job.Release.SetResult();
        await job.Completed.Task.WaitAsync(Timeout);
    }

    [Fact]
    public async Task QueueQuoteReport_WithFullQueue_Returns503WithRetryAfter()
    {
        var job = new BlockingJob();
        await using var app = CreateApp(job, services =>
        {
            services.RemoveAll<IBackgroundTaskQueue>();
            services.AddSingleton<IBackgroundTaskQueue>(new BackgroundTaskQueue(capacity: 1));
        });
        using var client = await SignInAsync(app);

        // The first job occupies the worker and the second one fills the queue.
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync(Url, null)).StatusCode);
        await job.Started.Task.WaitAsync(Timeout);
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync(Url, null)).StatusCode);

        var response = await client.PostAsync(Url, null).WaitAsync(Timeout);

        await response.AssertProblemAsync(HttpStatusCode.ServiceUnavailable);
        Assert.Equal(TimeSpan.FromSeconds(5), response.Headers.RetryAfter?.Delta);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-valid-token")]
    public async Task QueueQuoteReport_WithoutValidToken_Returns401AndQueuesNothing(string? token)
    {
        var job = new BlockingJob();
        await using var app = CreateApp(job);
        using var client = app.CreateClient();
        if (token is not null)
        {
            client.UseBearer(token);
        }

        var response = await client.PostAsync(Url, null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertNothingQueued(app, job);
    }

    [Fact]
    public async Task QueueQuoteReport_WithoutQuotesWriteScope_Returns403AndQueuesNothing()
    {
        var job = new BlockingJob();
        await using var app = CreateApp(job);
        using var client = app.CreateClient();
        client.UseBearer(JwtTestTokens.Create(
            app.Services.GetRequiredService<IOptions<JwtOptions>>().Value,
            scopes: [ApiPolicies.CollectionsWriteScope]));

        var response = await client.PostAsync(Url, null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertNothingQueued(app, job);
    }

    [Fact]
    public async Task ApplicationShutdown_WithRunningJob_CancelsTheJob()
    {
        var job = new BlockingJob();
        await using var app = CreateApp(job);
        using var client = await SignInAsync(app);
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync(Url, null)).StatusCode);
        await job.Started.Task.WaitAsync(Timeout);

        await app.DisposeAsync().AsTask().WaitAsync(Timeout); // stops the host

        await job.Cancelled.Task.WaitAsync(Timeout);
        Assert.False(job.Completed.Task.IsCompleted);
    }

    // Production registrations end to end, including the job's real five-second delay.
    [Fact]
    public async Task QueueQuoteReport_WithProductionJob_LogsQuoteCountWithRequestCorrelationId()
    {
        var sink = new ReportLogSink();
        await using var app = _factory!.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<ILogEventSink>(sink)));
        using var client = await SignInAsync(app);
        await client.CreateQuoteAsync();
        await client.CreateQuoteAsync();

        var response = await client.PostAsync(Url, null);
        var body = await response.Content.ReadFromJsonAsync<BackgroundJobAcceptedResponse>();

        var report = await sink.Report.Task.WaitAsync(Timeout);
        Assert.Equal(body!.JobId.ToString(), Property(report, "JobId"));
        Assert.Equal("2", Property(report, "QuoteCount"));

        var correlationId = Property(report, "CorrelationId");
        Assert.False(string.IsNullOrEmpty(correlationId));
        Assert.Equal(correlationId, sink.RequestCorrelationId);
    }

    private WebApplicationFactory<global::Program> CreateApp(
        BlockingJob job,
        Action<IServiceCollection>? configure = null) =>
        _factory!.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IQuoteReportJob>();
            services.AddSingleton<IQuoteReportJob>(job);
            configure?.Invoke(services);
        }));

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<global::Program> app)
    {
        var client = app.CreateClient();
        var tokens = await client.LoginAsync();
        return client.UseBearer(tokens.AccessToken);
    }

    private static void AssertNothingQueued(WebApplicationFactory<global::Program> app, BlockingJob job)
    {
        Assert.Equal(0, app.Services.GetRequiredService<IBackgroundTaskQueue>().Count);
        Assert.False(job.Started.Task.IsCompleted);
    }

    private static string? Property(LogEvent logEvent, string name) =>
        logEvent.Properties.TryGetValue(name, out var value) && value is ScalarValue scalar
            ? scalar.Value?.ToString()
            : null;

    /// <summary>Runs until the test releases it or the application cancels it.</summary>
    private sealed class BlockingJob : IQuoteReportJob
    {
        public TaskCompletionSource<BackgroundWorkItem> Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task ExecuteAsync(BackgroundWorkItem workItem, CancellationToken cancellationToken)
        {
            Started.TrySetResult(workItem);

            try
            {
                await Release.Task.WaitAsync(cancellationToken);
                Completed.TrySetResult();
            }
            catch (OperationCanceledException)
            {
                Cancelled.TrySetResult();
                throw;
            }
        }
    }

    /// <summary>Captures the report event and the correlation ID of the request that queued it.</summary>
    private sealed class ReportLogSink : ILogEventSink
    {
        public TaskCompletionSource<LogEvent> Report { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public volatile string? RequestCorrelationId;

        public void Emit(LogEvent logEvent)
        {
            if (Property(logEvent, "SourceContext") == typeof(QuoteReportJob).FullName)
            {
                Report.TrySetResult(logEvent);
            }
            else if (logEvent.MessageTemplate.Text.StartsWith("Handling ", StringComparison.Ordinal)
                && Property(logEvent, "RequestPath") == Url)
            {
                RequestCorrelationId = Property(logEvent, "CorrelationId");
            }
        }
    }
}
