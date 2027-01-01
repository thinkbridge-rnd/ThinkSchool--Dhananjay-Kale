using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.RateLimiting;
using Polly.Timeout;
using QuotesApi.Abstractions;
using QuotesApi.BackgroundJobs;
using QuotesApi.Infrastructure;
using QuotesApi.Tests.Logging;
using Serilog;
using Xunit.Abstractions;

namespace QuotesApi.Tests.Resilience;

/// <summary>
/// Runs the production publisher and resilience pipeline against a local HTTP server. No
/// Docker or database is needed. Tests shorten delays, and otherwise say which settings they change.
/// </summary>
public sealed class QuoteReportDeliveryTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string PipelineName = "QuoteReportDelivery-standard";

    private readonly InMemoryLogSink _logs = new();
    private readonly PollyEventCounter _metrics = new(PipelineName);
    private readonly List<ServiceProvider> _providers = [];
    private StubReportServer _server = null!;

    public async Task InitializeAsync() => _server = await StubReportServer.StartAsync();

    public async Task DisposeAsync()
    {
        foreach (var provider in _providers)
        {
            await provider.DisposeAsync();
        }

        await _server.DisposeAsync();
        _metrics.Dispose();
    }

    // ---------- configuration ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BlankBaseUrl_UsesDisabledPublisher_WithoutHttpClientOrLogs(string? baseUrl)
    {
        var services = CreateServices(baseUrl);

        var publisher = services.GetRequiredService<IQuoteReportPublisher>();
        await publisher.PublishAsync(Guid.NewGuid(), 3, CancellationToken.None);

        Assert.IsType<DisabledQuoteReportPublisher>(publisher);
        Assert.Null(services.GetService<IHttpClientFactory>());
        Assert.Empty(_logs.Events);
    }

    [Theory]
    [InlineData("secret-not-a-url")]
    [InlineData("ftp://secret.example")]
    [InlineData("http://user:secret@reports.example")]
    [InlineData("http://reports.example/?key=secret")]
    public void InvalidBaseUrl_Throws_NamingTheSettingButNotItsValue(string baseUrl)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => CreateServices(baseUrl));

        Assert.Contains("QuoteReportDelivery:BaseUrl", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionSettings_AreTheDocumentedOnes()
    {
        var services = CreateServices(_server.BaseAddress.ToString(), useProductionSettings: true);

        var options = services
            .GetRequiredService<IOptionsMonitor<HttpStandardResilienceOptions>>().Get(PipelineName);

        Assert.Equal(4, options.RateLimiter.DefaultRateLimiterOptions.PermitLimit);
        Assert.Equal(0, options.RateLimiter.DefaultRateLimiterOptions.QueueLimit);
        Assert.Equal(TimeSpan.FromSeconds(15), options.TotalRequestTimeout.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(2), options.AttemptTimeout.Timeout);
        Assert.Equal(3, options.Retry.MaxRetryAttempts);
        Assert.Equal(TimeSpan.FromMilliseconds(200), options.Retry.Delay);
        Assert.Equal(Polly.DelayBackoffType.Exponential, options.Retry.BackoffType);
        Assert.True(options.Retry.UseJitter);
        Assert.Equal(0.6, options.CircuitBreaker.FailureRatio);
        Assert.Equal(6, options.CircuitBreaker.MinimumThroughput);
        Assert.Equal(TimeSpan.FromSeconds(30), options.CircuitBreaker.SamplingDuration);
        Assert.Equal(TimeSpan.FromSeconds(30), options.CircuitBreaker.BreakDuration);
    }

    // ---------- delivery and retry ----------

    [Fact]
    public async Task Publish_SendsOnePutWithTheJobIdAndCount()
    {
        var jobId = Guid.NewGuid();

        await CreatePublisher().PublishAsync(jobId, 7, CancellationToken.None);

        var call = Assert.Single(_server.Calls);
        Assert.Equal("PUT", call.Method);
        Assert.Equal($"/reports/{jobId}", call.Path);
        using var body = JsonDocument.Parse(call.Body);
        Assert.Equal(jobId, body.RootElement.GetProperty("jobId").GetGuid());
        Assert.Equal(7, body.RootElement.GetProperty("quoteCount").GetInt32());
    }

    [Theory]
    [InlineData("api")]
    [InlineData("api/")]
    public async Task Publish_KeepsThePathOfTheBaseUrl(string path)
    {
        var jobId = Guid.NewGuid();
        var publisher = CreateServices(new Uri(_server.BaseAddress, path).ToString())
            .GetRequiredService<IQuoteReportPublisher>();

        await publisher.PublishAsync(jobId, 1, CancellationToken.None);

        Assert.Equal($"/api/reports/{jobId}", Assert.Single(_server.Calls).Path);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task IdempotentMethod_IsRetriedUntilItSucceeds(string method)
    {
        FailFirstCalls(2);

        using var response = await SendAsync(method);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(3, _server.Calls.Count);
        Assert.Equal(2, _metrics.Count("OnRetry"));
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PATCH")]
    [InlineData("PURGE")] // not a method the retry rule knows
    public async Task NonIdempotentMethod_WithServerError_IsSentOnce(string method)
    {
        FailFirstCalls(2);

        using var response = await SendAsync(method);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Single(_server.Calls);
        Assert.Equal(0, _metrics.Count("OnRetry"));
    }

    // Without a response, the retry rule knows the method only through RequestMethodHandler.
    [Theory]
    [InlineData("POST")]
    [InlineData("PATCH")]
    [InlineData("PURGE")] // not a method the retry rule knows
    public async Task NonIdempotentMethod_WithLostConnection_IsSentOnce(string method)
    {
        _server.Respond = (_, context) =>
        {
            context.Abort();
            return Task.CompletedTask;
        };

        await Assert.ThrowsAsync<HttpRequestException>(() => SendAsync(method));

        Assert.Single(_server.Calls);
        Assert.Equal(0, _metrics.Count("OnRetry"));
    }

    [Fact]
    public async Task Publish_WithPermanentError_IsNotRetried()
    {
        RespondWith(StatusCodes.Status404NotFound);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => CreatePublisher().PublishAsync(Guid.NewGuid(), 1, CancellationToken.None));

        Assert.Equal(HttpStatusCode.NotFound, exception.StatusCode);
        Assert.Single(_server.Calls);
    }

    // Following a 303 would send a GET without the report, and its 2xx would look like a delivery.
    [Theory]
    [InlineData(StatusCodes.Status301MovedPermanently)]
    [InlineData(StatusCodes.Status302Found)]
    [InlineData(StatusCodes.Status303SeeOther)]
    [InlineData(StatusCodes.Status307TemporaryRedirect)]
    [InlineData(StatusCodes.Status308PermanentRedirect)]
    public async Task Publish_WhenRedirected_FailsWithoutFollowingIt(int statusCode)
    {
        _server.Respond = (call, context) =>
        {
            if (call.Path == "/elsewhere")
            {
                return _server.StoreAndAcceptAsync(call, context);
            }

            context.Response.StatusCode = statusCode;
            context.Response.Headers.Location = "/elsewhere";
            return Task.CompletedTask;
        };

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => PublishAsync(CreatePublisher()));

        Assert.Equal(statusCode, (int?)exception.StatusCode);
        Assert.Single(_server.Calls);
        Assert.Empty(_server.Reports);
        Assert.Equal(0, _metrics.Count("OnRetry"));
    }

    [Fact]
    public async Task Publish_WhenEveryAttemptFails_WaitsLongerEachTime_ThenThrows()
    {
        RespondWith(StatusCodes.Status503ServiceUnavailable);
        var publisher = CreatePublisher(options => options.Retry.Delay = TimeSpan.FromMilliseconds(200));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => publisher.PublishAsync(Guid.NewGuid(), 1, CancellationToken.None));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
        var calls = _server.Calls;
        Assert.Equal(4, calls.Count);

        // Only lower bounds, a little below 200, 400 and 800 ms: a busy machine only adds time.
        var waits = calls.Zip(
            calls.Skip(1), (first, second) => Stopwatch.GetElapsedTime(first.Timestamp, second.Timestamp)).ToArray();
        output.WriteLine("Waits between attempts: " + string.Join(", ", waits.Select(Milliseconds)));
        Assert.True(waits[0] >= TimeSpan.FromMilliseconds(150), $"First wait: {waits[0]}");
        Assert.True(waits[1] >= TimeSpan.FromMilliseconds(350), $"Second wait: {waits[1]}");
        Assert.True(waits[2] >= TimeSpan.FromMilliseconds(750), $"Third wait: {waits[2]}");
    }

    [Fact]
    public async Task Publish_WhenTheResponseIsLost_SendsTheSameReportAgain_AndItIsStoredOnce()
    {
        _server.Respond = (call, context) =>
        {
            if (call.Number > 1)
            {
                return _server.StoreAndAcceptAsync(call, context);
            }

            // Processed, but the client never learns about it.
            _server.Store(call);
            context.Abort();
            return Task.CompletedTask;
        };
        var jobId = Guid.NewGuid();

        await CreatePublisher().PublishAsync(jobId, 5, CancellationToken.None);

        var calls = _server.Calls;
        Assert.Equal(2, calls.Count);
        Assert.All(calls, call => Assert.Equal("PUT", call.Method));
        Assert.Equal(calls[0].Path, calls[1].Path);
        Assert.Equal(calls[0].Body, calls[1].Body);
        var report = Assert.Single(_server.Reports);
        Assert.Equal($"/reports/{jobId}", report.Key);
    }

    // ---------- timeouts and cancellation ----------

    [Fact]
    public async Task AttemptTimeout_EndsAHangingAttempt_AndTheRetrySucceeds()
    {
        _server.Respond = (call, context) => call.Number == 1
            ? StubReportServer.HangAsync(context)
            : _server.StoreAndAcceptAsync(call, context);
        var publisher = CreatePublisher(
            options => options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(500));

        await publisher.PublishAsync(Guid.NewGuid(), 1, CancellationToken.None);

        Assert.Equal(2, _server.Calls.Count);
        Assert.Single(_server.Reports);
        Assert.True(_metrics.Count("OnTimeout") >= 1);
    }

    [Fact]
    public async Task TotalTimeout_EndsAllAttemptsTogether()
    {
        _server.Respond = (_, context) => StubReportServer.HangAsync(context);
        var publisher = CreatePublisher(options =>
        {
            options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(400);
            options.TotalRequestTimeout.Timeout = TimeSpan.FromMilliseconds(600);
        });

        var exception = await Assert.ThrowsAsync<TimeoutRejectedException>(
            () => publisher.PublishAsync(Guid.NewGuid(), 1, CancellationToken.None));

        // The total timeout ended the delivery, not the last attempt's timeout.
        Assert.Equal(TimeSpan.FromMilliseconds(600), exception.Timeout);
        Assert.InRange(_server.Calls.Count, 1, 2);
        Assert.Empty(_server.Reports);
    }

    [Fact]
    public async Task Cancellation_StopsTheDelivery_WithoutARetry()
    {
        _server.Respond = (_, context) => StubReportServer.HangAsync(context);
        var publisher = CreatePublisher(UseLongTimeouts);
        using var shutdown = new CancellationTokenSource();

        var delivery = publisher.PublishAsync(Guid.NewGuid(), 1, shutdown.Token);
        await _server.WaitForCallsAsync(1);
        await shutdown.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => delivery);
        Assert.Single(_server.Calls);
        Assert.Equal(0, _metrics.Count("OnRetry"));
    }

    [Fact]
    public async Task Cancellation_DuringTheRetryDelay_StopsTheDelivery()
    {
        RespondWith(StatusCodes.Status503ServiceUnavailable);
        var publisher = CreatePublisher(options =>
        {
            UseLongTimeouts(options);
            options.Retry.Delay = TimeSpan.FromSeconds(20);
        });
        using var shutdown = new CancellationTokenSource();

        var delivery = publisher.PublishAsync(Guid.NewGuid(), 1, shutdown.Token);
        // Polly reports the retry just before it starts waiting.
        Assert.True(
            SpinWait.SpinUntil(() => _metrics.Count("OnRetry") == 1, TimeSpan.FromSeconds(10)),
            "The retry delay did not start.");
        Assert.False(delivery.IsCompleted);
        await shutdown.CancelAsync();

        // Well before the 20 seconds are over; otherwise WaitAsync throws TimeoutException.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => delivery.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(_server.Calls);
    }

    [Fact]
    public async Task TotalTimeout_EndsALongRetryAfterDelay()
    {
        _server.Respond = (_, context) =>
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.Headers.RetryAfter = "60";
            return Task.CompletedTask;
        };
        var publisher = CreatePublisher(
            options => options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(2));

        var exception = await Assert.ThrowsAsync<TimeoutRejectedException>(
            () => PublishAsync(publisher).WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.Equal(TimeSpan.FromSeconds(2), exception.Timeout);
        // With the 10 ms test delay, a second call would have arrived if Retry-After were ignored.
        Assert.Single(_server.Calls);
    }

    // ---------- bulkhead ----------

    // The background worker delivers one report at a time, so only a test reaches this limit today.
    [Fact]
    public async Task Bulkhead_RejectsTheFifthConcurrentDelivery_AndRecovers()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.Respond = async (call, context) =>
        {
            await release.Task;
            await _server.StoreAndAcceptAsync(call, context);
        };
        var publisher = CreatePublisher(UseLongTimeouts);

        var running = Enumerable.Range(0, 4)
            .Select(_ => publisher.PublishAsync(Guid.NewGuid(), 1, CancellationToken.None))
            .ToArray();
        await _server.WaitForCallsAsync(4);

        await Assert.ThrowsAsync<RateLimiterRejectedException>(
            () => publisher.PublishAsync(Guid.NewGuid(), 1, CancellationToken.None));
        Assert.Equal(4, _server.Calls.Count); // the fifth never reached the receiver
        Assert.Equal(1, _metrics.Count("OnRateLimiterRejected"));

        release.SetResult();
        await Task.WhenAll(running);
        await publisher.PublishAsync(Guid.NewGuid(), 1, CancellationToken.None);

        Assert.Equal(5, _server.Reports.Count);
    }

    // ---------- circuit breaker ----------

    [Fact]
    public async Task CircuitBreaker_CountsAttempts_AndOpensDuringTheSecondFailedReport()
    {
        RespondWith(StatusCodes.Status500InternalServerError);
        var publisher = CreatePublisher();

        await Assert.ThrowsAsync<HttpRequestException>(
            () => publisher.PublishAsync(Guid.NewGuid(), 1, CancellationToken.None));
        Assert.Equal(4, _server.Calls.Count);

        // The sixth failed attempt opens the circuit, which also ends this report's retries.
        await Assert.ThrowsAsync<BrokenCircuitException>(
            () => publisher.PublishAsync(Guid.NewGuid(), 1, CancellationToken.None));
        Assert.Equal(6, _server.Calls.Count);
        Assert.Equal(1, _metrics.Count("OnCircuitOpened"));
    }

    // The app creates a scope, and with it a publisher, for every job.
    [Fact]
    public async Task CircuitBreaker_IsSharedByPublishersFromDifferentScopes()
    {
        RespondWith(StatusCodes.Status500InternalServerError);
        var services = CreateServices(_server.BaseAddress.ToString());
        await using var firstJob = services.CreateAsyncScope();
        await using var secondJob = services.CreateAsyncScope();
        await using var thirdJob = services.CreateAsyncScope();
        var first = firstJob.ServiceProvider.GetRequiredService<IQuoteReportPublisher>();
        var second = secondJob.ServiceProvider.GetRequiredService<IQuoteReportPublisher>();
        var third = thirdJob.ServiceProvider.GetRequiredService<IQuoteReportPublisher>();
        Assert.NotSame(first, second);
        Assert.NotSame(second, third);

        // Four failed attempts from the first job and two from the second open the circuit.
        await Assert.ThrowsAsync<HttpRequestException>(() => PublishAsync(first));
        await Assert.ThrowsAsync<BrokenCircuitException>(() => PublishAsync(second));
        Assert.Equal(6, _server.Calls.Count);

        // The third job has made no calls of its own, but finds the circuit open.
        await Assert.ThrowsAsync<BrokenCircuitException>(() => PublishAsync(third));
        Assert.Equal(6, _server.Calls.Count);
    }

    [Fact]
    public async Task CircuitBreaker_GoesFromClosedToOpenToHalfOpenToClosed()
    {
        var breakDuration = TimeSpan.FromSeconds(1);
        var state = new CircuitBreakerStateProvider();
        var publisher = CreatePublisher(options => UseShortBreak(options, state, breakDuration));

        // CLOSED: reports are delivered.
        await PublishAsync(publisher);
        AssertState(CircuitState.Closed, state);
        Assert.Single(_server.Calls);

        // OPEN: both attempts fail, which makes two failures in three calls.
        RespondWith(StatusCodes.Status500InternalServerError);
        await Assert.ThrowsAsync<HttpRequestException>(() => PublishAsync(publisher));
        AssertState(CircuitState.Open, state);
        Assert.Equal(3, _server.Calls.Count);

        // Still OPEN: rejected without calling the receiver.
        await Assert.ThrowsAsync<BrokenCircuitException>(() => PublishAsync(publisher));
        Assert.Equal(3, _server.Calls.Count);

        // The end of the break changes nothing by itself. The next call is the probe.
        await Task.Delay(breakDuration + TimeSpan.FromMilliseconds(300));
        AssertState(CircuitState.Open, state);

        // HALF-OPEN: one probe runs, and other calls are still rejected.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.Respond = async (call, context) =>
        {
            await release.Task;
            await _server.StoreAndAcceptAsync(call, context);
        };
        var probe = PublishAsync(publisher);
        await _server.WaitForCallsAsync(4);
        AssertState(CircuitState.HalfOpen, state);
        await Assert.ThrowsAsync<BrokenCircuitException>(() => PublishAsync(publisher));
        Assert.Equal(4, _server.Calls.Count);

        // CLOSED: the probe succeeds and deliveries continue.
        release.SetResult();
        await probe;
        AssertState(CircuitState.Closed, state);
        await PublishAsync(publisher);
        Assert.Equal(5, _server.Calls.Count);

        string[] expected = ["OnCircuitOpened", "OnCircuitHalfOpened", "OnCircuitClosed"];
        WriteEvidence();
        Assert.Equal(expected, CircuitEventsInLogs());
        Assert.Equal(expected, _metrics.Events.Where(IsCircuitEvent));
    }

    [Fact]
    public async Task CircuitBreaker_WhenTheProbeFails_OpensAgain()
    {
        var breakDuration = TimeSpan.FromSeconds(1);
        var state = new CircuitBreakerStateProvider();
        var publisher = CreatePublisher(options => UseShortBreak(options, state, breakDuration));
        RespondWith(StatusCodes.Status500InternalServerError);

        await Assert.ThrowsAsync<HttpRequestException>(() => PublishAsync(publisher));
        AssertState(CircuitState.Open, state);
        Assert.Equal(2, _server.Calls.Count);

        await Task.Delay(breakDuration + TimeSpan.FromMilliseconds(300));

        // The probe reaches the receiver and fails. Its retry meets the open circuit.
        await Assert.ThrowsAsync<BrokenCircuitException>(() => PublishAsync(publisher));
        AssertState(CircuitState.Open, state);
        Assert.Equal(3, _server.Calls.Count);

        WriteEvidence();
        Assert.Equal(["OnCircuitOpened", "OnCircuitHalfOpened", "OnCircuitOpened"], CircuitEventsInLogs());
    }

    // ---------- helpers ----------

    private ServiceProvider CreateServices(
        string? baseUrl,
        Action<HttpStandardResilienceOptions>? configure = null,
        bool useProductionSettings = false)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["QuoteReportDelivery:BaseUrl"] = baseUrl })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddSerilog(
            new LoggerConfiguration().WriteTo.Sink(_logs).CreateLogger(), dispose: true));
        services.AddQuoteReportDelivery(configuration);

        if (!useProductionSettings)
        {
            // Registered after the production settings, so these win.
            services.ConfigureAll<HttpStandardResilienceOptions>(options =>
            {
                options.Retry.Delay = TimeSpan.FromMilliseconds(10);
                options.Retry.UseJitter = false;
                configure?.Invoke(options);
            });
        }

        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
        return provider;
    }

    private IQuoteReportPublisher CreatePublisher(Action<HttpStandardResilienceOptions>? configure = null)
    {
        var publisher = CreateServices(_server.BaseAddress.ToString(), configure)
            .GetRequiredService<IQuoteReportPublisher>();
        Assert.IsType<QuoteReportPublisher>(publisher);
        return publisher;
    }

    private static Task PublishAsync(IQuoteReportPublisher publisher) =>
        publisher.PublishAsync(Guid.NewGuid(), 1, CancellationToken.None);

    /// <summary>Sends any method through the same client and pipeline that the publisher uses.</summary>
    private async Task<HttpResponseMessage> SendAsync(string method)
    {
        var client = CreateServices(_server.BaseAddress.ToString())
            .GetRequiredService<IHttpClientFactory>().CreateClient(QuoteReportDeliveryExtensions.ClientName);
        using var request = new HttpRequestMessage(new HttpMethod(method), "reports/1");
        if (method is not ("GET" or "DELETE"))
        {
            request.Content = JsonContent.Create(new { quoteCount = 1 });
        }

        return await client.SendAsync(request);
    }

    private void RespondWith(int statusCode) => _server.Respond = (_, context) =>
    {
        context.Response.StatusCode = statusCode;
        return Task.CompletedTask;
    };

    private void FailFirstCalls(int count) => _server.Respond = (call, context) =>
    {
        context.Response.StatusCode = call.Number <= count
            ? StatusCodes.Status503ServiceUnavailable
            : StatusCodes.Status204NoContent;
        return Task.CompletedTask;
    };

    // For tests that hold a call open: no timeout may end it first.
    private static void UseLongTimeouts(HttpStandardResilienceOptions options)
    {
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(15);
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(30);
    }

    private static void UseShortBreak(
        HttpStandardResilienceOptions options, CircuitBreakerStateProvider state, TimeSpan breakDuration)
    {
        UseLongTimeouts(options);
        options.Retry.MaxRetryAttempts = 1;
        options.CircuitBreaker.MinimumThroughput = 2;
        options.CircuitBreaker.BreakDuration = breakDuration;
        options.CircuitBreaker.StateProvider = state;
    }

    private void AssertState(CircuitState expected, CircuitBreakerStateProvider state)
    {
        output.WriteLine($"{DateTimeOffset.Now:HH:mm:ss.fff} state {state.CircuitState}, calls {_server.Calls.Count}");
        Assert.Equal(expected, state.CircuitState);
    }

    private static bool IsCircuitEvent(string name) => name.StartsWith("OnCircuit", StringComparison.Ordinal);

    private IEnumerable<string> CircuitEventsInLogs() => _logs.Events
        .Where(logEvent => InMemoryLogSink.SourceContext(logEvent) == "Polly")
        .Select(logEvent => InMemoryLogSink.GetString(logEvent, "EventName"))
        .OfType<string>()
        .Where(IsCircuitEvent);

    private void WriteEvidence()
    {
        output.WriteLine("Polly log events:");
        foreach (var logEvent in _logs.Events.Where(item => InMemoryLogSink.SourceContext(item) == "Polly"))
        {
            output.WriteLine(
                $"{logEvent.Timestamp:HH:mm:ss.fff} [{logEvent.Level}] " +
                logEvent.RenderMessage(CultureInfo.InvariantCulture));
        }

        output.WriteLine("Polly metric resilience.polly.strategy.events:");
        foreach (var group in _metrics.Events.GroupBy(name => name))
        {
            output.WriteLine($"{group.Key} = {group.Count()}");
        }
    }

    private static string Milliseconds(TimeSpan time) =>
        time.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) + " ms";

    /// <summary>Collects Polly's own event metric for one pipeline.</summary>
    private sealed class PollyEventCounter : IDisposable
    {
        private readonly ConcurrentQueue<string> _events = new();
        private readonly MeterListener _listener = new();

        public PollyEventCounter(string pipelineName)
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == "Polly" && instrument.Name == "resilience.polly.strategy.events")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<int>((_, _, tags, _) =>
            {
                string? pipeline = null;
                string? eventName = null;
                foreach (var tag in tags)
                {
                    if (tag.Key == "pipeline.name")
                    {
                        pipeline = tag.Value as string;
                    }
                    else if (tag.Key == "event.name")
                    {
                        eventName = tag.Value as string;
                    }
                }

                if (pipeline == pipelineName && eventName is not null)
                {
                    _events.Enqueue(eventName);
                }
            });
            _listener.Start();
        }

        public IReadOnlyList<string> Events => _events.ToArray();

        public int Count(string eventName) => _events.Count(name => name == eventName);

        public void Dispose() => _listener.Dispose();
    }
}
