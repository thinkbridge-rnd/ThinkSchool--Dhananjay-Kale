using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Exporter;
using OpenTelemetry.Trace;
using QuotesApi.Auth;
using QuotesApi.Diagnostics;
using QuotesApi.Infrastructure;
using QuotesApi.Middleware;
using QuotesApi.Repositories;
using QuotesApi.Tests.Logging;
using Serilog.Events;

namespace QuotesApi.Tests.Tracing;

// Integration tests: the real QuotesApi pipeline (JWT auth, EF Core migrations
// on SQL Server, Serilog from configuration, exception handler) with the
// real OpenTelemetry TracerProvider. Spans are captured in memory.
[Collection("SQL Server collection")]
public sealed class OpenTelemetryTracingTests(MsSqlContainerFixture sqlServer)
{
    private const string EfCoreSource = "OpenTelemetry.Instrumentation.EntityFrameworkCore";

    // ---------- 1. configuration and service registration ----------

    [Fact]
    public void Registration_TracerProviderAndDecoratedRepositoriesAreResolvable()
    {
        using var host = new TracingTestHost(sqlServer);
        using var scope = host.Factory.Services.CreateScope();

        Assert.NotNull(host.Factory.Services.GetService<TracerProvider>());
        Assert.IsType<TracingQuoteRepository>(scope.ServiceProvider.GetRequiredService<IQuoteRepository>());
        Assert.IsType<TracingCollectionRepository>(scope.ServiceProvider.GetRequiredService<ICollectionRepository>());
    }

    [Fact]
    public async Task MissingOtlpEndpoint_AppStarts_ExportDisabled_SpansStillCreated()
    {
        using var host = new TracingTestHost(sqlServer);

        var status = host.Factory.Services.GetRequiredService<TracingExportStatus>();
        Assert.False(status.Enabled);
        Assert.False(status.Misconfigured);

        var response = await host.Factory.CreateClient().GetAsync("/api/quotes");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await host.WaitForServerSpanAsync("GET", "/api/quotes");

        Assert.Contains(host.Sink.Events, e =>
            e.Level == LogEventLevel.Information
            && e.MessageTemplate.Text == "OpenTelemetry tracing: {Reason}");
    }

    [Theory]
    [InlineData("not a uri")]
    [InlineData("ftp://collector:4317")]
    public async Task InvalidOtlpEndpoint_AppStillStartsAndServes_WarningLogged(string endpoint)
    {
        using var host = new TracingTestHost(sqlServer, new Dictionary<string, string?>
        {
            [TelemetryExtensions.OtlpEndpointKey] = endpoint
        });

        var response = await host.Factory.CreateClient().GetAsync("/api/quotes");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var status = host.Factory.Services.GetRequiredService<TracingExportStatus>();
        Assert.False(status.Enabled);
        Assert.True(status.Misconfigured);

        var warning = Assert.Single(host.Sink.Events, e =>
            e.Level == LogEventLevel.Warning && e.MessageTemplate.Text == "OpenTelemetry tracing: {Reason}");
        Assert.DoesNotContain(endpoint, warning.RenderMessage());
    }

    [Fact]
    public async Task ConfiguredOtlpEndpoint_EnablesExport_FromConfigurationNotCode()
    {
        // Port 1 on loopback: nothing listens, so the exporter's background
        // sends fail quietly. The request path must not be affected.
        using var host = new TracingTestHost(sqlServer, new Dictionary<string, string?>
        {
            [TelemetryExtensions.OtlpEndpointKey] = "http://127.0.0.1:1",
            [TelemetryExtensions.OtlpProtocolKey] = "grpc"
        });

        var status = host.Factory.Services.GetRequiredService<TracingExportStatus>();
        Assert.True(status.Enabled);
        Assert.Equal(new Uri("http://127.0.0.1:1"), status.Endpoint);
        Assert.Equal(OtlpExportProtocol.Grpc, status.Protocol);

        var response = await host.Factory.CreateClient().GetAsync("/api/quotes");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(host.Sink.Events, e =>
            e.MessageTemplate.Text.StartsWith("OpenTelemetry tracing: exporting spans via OTLP")
            && InMemoryLogSink.GetString(e, "OtlpEndpoint") == "http://127.0.0.1:1");
    }

    [Fact]
    public async Task ConfiguredHttpProtobufEndpoint_ActuallyExportsTheRequestTrace_ToOtlpReceiver()
    {
        // A local fake OTLP/HTTP collector: records every POST to /v1/traces.
        var received = new ConcurrentQueue<(string Path, string? ContentType, byte[] Body)>();
        var receiverBuilder = WebApplication.CreateSlimBuilder();
        receiverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var receiver = receiverBuilder.Build();
        receiver.MapPost("/v1/traces", async (HttpRequest request) =>
        {
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body);
            received.Enqueue((request.Path.Value ?? string.Empty, request.ContentType, body.ToArray()));
            return Results.Ok();
        });
        await receiver.StartAsync();

        ActivityTraceId traceId;
        using (var host = new TracingTestHost(sqlServer, new Dictionary<string, string?>
        {
            // Base address only: the app appends /v1/traces for http/protobuf.
            [TelemetryExtensions.OtlpEndpointKey] = receiver.Urls.First(),
            [TelemetryExtensions.OtlpProtocolKey] = "http/protobuf"
        }))
        {
            var response = await host.Factory.CreateClient().GetAsync("/api/quotes");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            traceId = (await host.WaitForServerSpanAsync("GET", "/api/quotes")).TraceId;

            Assert.True(host.Factory.Services.GetRequiredService<TracerProvider>().ForceFlush(10_000));
        }

        // The OTLP protobuf payload carries trace ids as raw 16-byte fields.
        var traceIdBytes = new byte[16];
        traceId.CopyTo(traceIdBytes);
        Assert.Contains(received, r =>
            r.Path == "/v1/traces"
            && r.ContentType == "application/x-protobuf"
            && r.Body.AsSpan().IndexOf(traceIdBytes) >= 0);
    }

    [Fact]
    public void EndpointWithUserInfo_IsNeverLogged_WithCredentials()
    {
        using var host = new TracingTestHost(sqlServer, new Dictionary<string, string?>
        {
            [TelemetryExtensions.OtlpEndpointKey] = "http://otel-user:s3cr3t-value@127.0.0.1:1"
        });

        Assert.True(host.Factory.Services.GetRequiredService<TracingExportStatus>().Enabled);
        var startup = Assert.Single(host.Sink.Events, e =>
            e.MessageTemplate.Text.StartsWith("OpenTelemetry tracing: exporting spans via OTLP"));
        Assert.Equal("http://127.0.0.1:1", InMemoryLogSink.GetString(startup, "OtlpEndpoint"));
        Assert.DoesNotContain(host.Sink.Events, e => e.RenderMessage().Contains("s3cr3t-value"));
    }

    // ---------- 2/3. incoming HTTP, custom spans and EF Core nesting ----------

    [Fact]
    public async Task GetQuotes_ProducesServerSpan_WithCustomChild_AndEfCoreGrandchildren()
    {
        using var host = new TracingTestHost(sqlServer);

        var response = await host.Factory.CreateClient().GetAsync("/api/quotes?page=1&size=5");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var server = await host.WaitForServerSpanAsync("GET", "/api/quotes");
        // Route template as ASP.NET Core composes it: group "/api/quotes" + pattern "".
        Assert.Equal("/api/quotes/", TracingTestHost.Tag(server, "http.route"));
        Assert.Equal("200", TracingTestHost.Tag(server, "http.response.status_code"));
        Assert.NotEqual(ActivityStatusCode.Error, server.Status);

        var custom = Assert.Single(host.SpansInTrace(server.TraceId), s => s.DisplayName == "quotes.get_page");
        Assert.Equal(QuotesApiTelemetry.ActivitySourceName, custom.Source.Name);
        Assert.Equal(ActivityKind.Internal, custom.Kind);
        Assert.Equal(server.SpanId, custom.ParentSpanId);
        Assert.Equal(ActivityStatusCode.Ok, custom.Status);
        Assert.Equal("get_page", TracingTestHost.Tag(custom, QuotesApiTelemetry.OperationTag));
        Assert.Equal("5", TracingTestHost.Tag(custom, "quotes.page_size"));
        Assert.NotNull(TracingTestHost.Tag(custom, QuotesApiTelemetry.ResultCountTag));

        // COUNT + page query, both children of the custom span, both client spans.
        var efSpans = host.SpansInTrace(server.TraceId).Where(s => s.Source.Name == EfCoreSource).ToList();
        Assert.True(efSpans.Count >= 2, $"Expected >= 2 EF Core spans, got {efSpans.Count}");
        Assert.All(efSpans, ef =>
        {
            Assert.Equal(custom.SpanId, ef.ParentSpanId);
            Assert.Equal(ActivityKind.Client, ef.Kind);
        });

        // Query parameter values are not captured on EF spans.
        Assert.DoesNotContain(efSpans.SelectMany(s => s.TagObjects), t => t.Key.StartsWith("db.query.parameter"));
    }

    [Fact]
    public async Task AuthenticatedCreate_ProducesCreateSpan_WithQuoteId_AndNoSensitiveTags()
    {
        using var host = new TracingTestHost(sqlServer);
        var client = host.Factory.CreateClient();
        var token = await host.Factory.LoginAsync(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        const string author = "Unique Author 7c1f";
        const string text = "Unique quote text 7c1f for tracing.";
        var response = await client.PostAsJsonAsync("/api/quotes", new { author, text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var quoteId = body.RootElement.GetProperty("id").GetInt32().ToString();

        var server = await host.WaitForServerSpanAsync("POST", "/api/quotes");
        Assert.Equal("201", TracingTestHost.Tag(server, "http.response.status_code"));

        var create = Assert.Single(host.SpansInTrace(server.TraceId), s => s.DisplayName == "quotes.create");
        Assert.Equal(server.SpanId, create.ParentSpanId);
        Assert.Equal(ActivityStatusCode.Ok, create.Status);
        Assert.Equal(quoteId, TracingTestHost.Tag(create, QuotesApiTelemetry.QuoteIdTag));
        Assert.Equal("created", TracingTestHost.Tag(create, QuotesApiTelemetry.ResultTag));
        Assert.Contains(host.SpansInTrace(server.TraceId),
            s => s.Source.Name == EfCoreSource && s.ParentSpanId == create.SpanId);

        // No span recorded during login or create carries credentials, the
        // token, the user's e-mail or the quote content.
        var forbidden = new[] { AuthTestHelpers.TestPassword, AuthTestHelpers.TestEmail, token, author, text };
        var allTagValues = host.Processor.Spans
            .SelectMany(s => s.TagObjects.Select(t => Convert.ToString(t.Value) ?? string.Empty)
                .Concat(s.Events.SelectMany(e => e.Tags.Select(t => Convert.ToString(t.Value) ?? string.Empty))))
            .ToList();
        foreach (var value in forbidden)
        {
            Assert.DoesNotContain(allTagValues, tag => tag.Contains(value, StringComparison.Ordinal));
        }
        Assert.DoesNotContain(host.Processor.Spans.SelectMany(s => s.TagObjects),
            t => t.Key is "enduser.id" or "user.id" or "http.request.header.authorization");
    }

    // ---------- 4. Serilog TraceId / SpanId correlation ----------

    [Fact]
    public async Task SerilogEvents_CarrySameTraceIdAsExportedServerSpan_AndSpanIdOfEnclosingSpan()
    {
        using var host = new TracingTestHost(sqlServer);
        var client = await host.Factory.CreateAuthenticatedClientAsync();

        var response = await client.PostAsJsonAsync("/api/quotes",
            new { author = "Correlation Author", text = "Correlation text for log and trace." });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var server = await host.WaitForServerSpanAsync("POST", "/api/quotes");
        var create = Assert.Single(host.SpansInTrace(server.TraceId), s => s.DisplayName == "quotes.create");

        // All request-scoped log events (same CorrelationId as the middleware
        // log for this request) share the server span's W3C TraceId.
        var handling = host.Sink.Events.Last(e =>
            InMemoryLogSink.SourceContext(e) == typeof(CorrelationIdLoggingMiddleware).FullName
            && InMemoryLogSink.GetString(e, "RequestMethod") == "POST"
            && InMemoryLogSink.GetString(e, "RequestPath") == "/api/quotes");
        var correlationId = InMemoryLogSink.GetString(handling, CorrelationIdLoggingMiddleware.CorrelationIdPropertyName);
        var requestEvents = host.Sink.Events
            .Where(e => InMemoryLogSink.GetString(e, CorrelationIdLoggingMiddleware.CorrelationIdPropertyName) == correlationId)
            .ToList();
        Assert.True(requestEvents.Count >= 4);
        Assert.All(requestEvents, e =>
        {
            Assert.NotNull(e.TraceId);
            Assert.Equal(server.TraceId.ToHexString(), e.TraceId!.Value.ToHexString());
            Assert.NotNull(e.SpanId);
        });

        // Endpoint log (outside the custom span) -> server span's SpanId.
        var endpointLog = Assert.Single(requestEvents, e => e.MessageTemplate.Text == "Quote {QuoteId} created");
        Assert.Equal(server.SpanId.ToHexString(), endpointLog.SpanId!.Value.ToHexString());

        // Repository log (inside quotes.create) -> the custom span's SpanId.
        var repositoryLog = Assert.Single(requestEvents, e => e.MessageTemplate.Text == "Created quote {QuoteId} by {Author}");
        Assert.Equal(create.SpanId.ToHexString(), repositoryLog.SpanId!.Value.ToHexString());
    }

    [Fact]
    public async Task GetQuotes_CacheMissKeepsRequestContext_AndCacheHitRunsNoQuery()
    {
        const string url = "/api/quotes?page=1&size=7";
        var probe = new LoggingCommandInterceptor();
        using var host = new TracingTestHost(sqlServer, interceptor: probe);
        var client = host.Factory.CreateClient();
        probe.Logger = host.Factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SqlProbe");

        // Miss: the load runs inside this request's trace and log context.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(url)).StatusCode);
        var miss = await host.WaitForServerSpanAsync("GET", "/api/quotes");
        var repository = Assert.Single(host.SpansInTrace(miss.TraceId), s => s.DisplayName == "quotes.get_page");
        Assert.Equal(miss.SpanId, repository.ParentSpanId);

        var commands = SqlProbeEvents();
        Assert.Equal(2, commands.Count); // COUNT and the page query
        var missCorrelationId = CorrelationIdOf(miss);
        Assert.False(string.IsNullOrEmpty(missCorrelationId));
        Assert.All(commands, e =>
        {
            Assert.Equal(miss.TraceId.ToHexString(), e.TraceId?.ToHexString());
            Assert.Equal(missCorrelationId,
                InMemoryLogSink.GetString(e, CorrelationIdLoggingMiddleware.CorrelationIdPropertyName));
        });

        // Hit: a new trace and CorrelationId, but no repository call and no SQL command.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(url)).StatusCode);
        var hit = await host.WaitForSpanAsync(s =>
            s.Kind == ActivityKind.Server
            && s.TraceId != miss.TraceId
            && TracingTestHost.Tag(s, "url.path") == "/api/quotes");
        Assert.NotEqual(missCorrelationId, CorrelationIdOf(hit));
        Assert.Equal(hit.SpanId, Assert.Single(host.SpansInTrace(hit.TraceId)).SpanId);
        Assert.Single(host.Processor.Spans, s => s.DisplayName == "quotes.get_page");
        Assert.Equal(2, SqlProbeEvents().Count);

        List<LogEvent> SqlProbeEvents() =>
            host.Sink.Events.Where(e => InMemoryLogSink.SourceContext(e) == "SqlProbe").ToList();

        string? CorrelationIdOf(Activity server) => InMemoryLogSink.GetString(
            Assert.Single(host.Sink.Events, e =>
                InMemoryLogSink.SourceContext(e) == typeof(CorrelationIdLoggingMiddleware).FullName
                && e.TraceId?.ToHexString() == server.TraceId.ToHexString()),
            CorrelationIdLoggingMiddleware.CorrelationIdPropertyName);
    }

    [Fact]
    public async Task TwoRequests_HaveDistinctTraceIds_InSpansAndLogs()
    {
        using var host = new TracingTestHost(sqlServer);
        var client = host.Factory.CreateClient();

        await client.GetAsync("/api/quotes");
        var first = await host.WaitForServerSpanAsync("GET", "/api/quotes");
        await client.GetAsync("/api/quotes/424242");
        var second = await host.WaitForServerSpanAsync("GET", "/api/quotes/424242");

        Assert.NotEqual(first.TraceId, second.TraceId);
        Assert.Contains(host.Sink.Events, e => e.TraceId?.ToHexString() == first.TraceId.ToHexString());
        Assert.Contains(host.Sink.Events, e => e.TraceId?.ToHexString() == second.TraceId.ToHexString());
    }

    // ---------- 5. error status and exception recording ----------

    [Fact]
    public async Task DatabaseFailure_CustomSpanIsError_WithRedactedExceptionEvent_ServerSpanIs500()
    {
        var interceptor = new FailingCommandInterceptor();
        using var host = new TracingTestHost(sqlServer, interceptor: interceptor);
        var client = host.Factory.CreateClient();
        await client.GetAsync("/api/quotes/1"); // warm-up: startup done, interceptor still off

        interceptor.Enabled = true;
        var response = await client.GetAsync("/api/quotes");
        interceptor.Enabled = false;
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        var server = await host.WaitForServerSpanAsync("GET", "/api/quotes");
        Assert.Equal("500", TracingTestHost.Tag(server, "http.response.status_code"));
        Assert.Equal(ActivityStatusCode.Error, server.Status);

        var custom = Assert.Single(host.SpansInTrace(server.TraceId), s => s.DisplayName == "quotes.get_page");
        Assert.Equal(ActivityStatusCode.Error, custom.Status);
        Assert.Equal(nameof(SimulatedDatabaseException), custom.StatusDescription);
        Assert.Equal(typeof(SimulatedDatabaseException).FullName, TracingTestHost.Tag(custom, "error.type"));
        Assert.Equal("error", TracingTestHost.Tag(custom, QuotesApiTelemetry.ResultTag));

        var exceptionEvent = Assert.Single(custom.Events, e => e.Name == "exception");
        var eventTags = exceptionEvent.Tags.ToDictionary(t => t.Key, t => Convert.ToString(t.Value));
        Assert.Equal(typeof(SimulatedDatabaseException).FullName, eventTags["exception.type"]);
        Assert.False(string.IsNullOrEmpty(eventTags["exception.stacktrace"]));

        // The exception message never reaches the trace.
        var everything = host.SpansInTrace(server.TraceId)
            .SelectMany(s => s.TagObjects.Select(t => Convert.ToString(t.Value) ?? string.Empty)
                .Concat(s.Events.SelectMany(e => e.Tags.Select(t => Convert.ToString(t.Value) ?? string.Empty)))
                .Append(s.StatusDescription ?? string.Empty));
        Assert.DoesNotContain(everything, v => v.Contains(FailingCommandInterceptor.SensitiveMessage));

        // The error log written by ApiExceptionHandler is correlated with the trace.
        var errorLog = Assert.Single(host.Sink.Events, e =>
            e.Level == LogEventLevel.Error && InMemoryLogSink.SourceContext(e) == typeof(ApiExceptionHandler).FullName);
        Assert.Equal(server.TraceId.ToHexString(), errorLog.TraceId!.Value.ToHexString());
    }

    // ---------- outbound HttpClient instrumentation (incl. downstream failure) ----------

    [Fact]
    public async Task OutboundHttpClient_IsTraced_PropagatesContext_AndDownstreamFailureMarksCustomSpanError()
    {
        await using var downstream = await StartDownstreamAsync();
        using var host = new TracingTestHost(sqlServer);
        _ = host.Factory.Services.GetRequiredService<TracerProvider>();

        using var http = new HttpClient { BaseAddress = downstream.BaseAddress };

        ActivityTraceId traceId;
        using (var operation = QuotesApiTelemetry.StartOperation("downstream.call", "downstream_call"))
        {
            Assert.NotNull(operation);
            traceId = operation!.TraceId;
            try
            {
                using var ok = await http.GetAsync("/ok");
                Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

                using var failed = await http.GetAsync("/fail");
                failed.EnsureSuccessStatusCode();
                Assert.Fail("Expected HttpRequestException");
            }
            catch (HttpRequestException exception)
            {
                operation.MarkFailed(exception);
            }
        }

        var parent = await host.WaitForSpanAsync(s => s.TraceId == traceId && s.DisplayName == "downstream.call");
        Assert.Equal(ActivityStatusCode.Error, parent.Status);
        Assert.Equal("503", TracingTestHost.Tag(parent, "http.response.status_code"));

        var clientSpans = host.SpansInTrace(traceId)
            .Where(s => s.Kind == ActivityKind.Client && s.Source.Name == "System.Net.Http").ToList();
        Assert.Equal(2, clientSpans.Count);
        Assert.All(clientSpans, s => Assert.Equal(parent.SpanId, s.ParentSpanId));
        var failedClient = Assert.Single(clientSpans, s => TracingTestHost.Tag(s, "http.response.status_code") == "503");
        Assert.Equal(ActivityStatusCode.Error, failedClient.Status);

        // W3C traceparent was propagated: the downstream server span joins the same trace.
        var downstreamServer = await host.WaitForSpanAsync(s =>
            s.TraceId == traceId && s.Kind == ActivityKind.Server && TracingTestHost.Tag(s, "url.path") == "/fail");
        Assert.Equal(failedClient.SpanId, downstreamServer.ParentSpanId);
    }

    // ---------- 7. authentication and authorization unchanged ----------

    [Fact]
    public async Task UnauthenticatedWrite_Still401_TracedWithoutReachingRepository()
    {
        using var host = new TracingTestHost(sqlServer);
        var response = await host.Factory.CreateClient()
            .PostAsJsonAsync("/api/quotes", new { author = "A", text = "Unauthenticated attempt text." });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var server = await host.WaitForServerSpanAsync("POST", "/api/quotes");
        Assert.Equal("401", TracingTestHost.Tag(server, "http.response.status_code"));
        Assert.DoesNotContain(host.SpansInTrace(server.TraceId), s => s.Source.Name == QuotesApiTelemetry.ActivitySourceName);
    }

    [Fact]
    public async Task TokenWithoutRequiredScope_Still403_TracedWithoutReachingRepository()
    {
        using var host = new TracingTestHost(sqlServer);
        var client = host.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", AuthTestHelpers.CreateTokenWithScopes(ApiPolicies.CollectionsWriteScope));

        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "A", text = "Wrong scope attempt text." });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var server = await host.WaitForServerSpanAsync("POST", "/api/quotes");
        Assert.Equal("403", TracingTestHost.Tag(server, "http.response.status_code"));
        Assert.DoesNotContain(host.SpansInTrace(server.TraceId), s => s.Source.Name == QuotesApiTelemetry.ActivitySourceName);
    }

    [Fact]
    public async Task CollectionsEndpoint_WithValidScope_StillWorks_AndIsTraced()
    {
        using var host = new TracingTestHost(sqlServer);
        var client = host.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", AuthTestHelpers.CreateTokenWithScopes(ApiPolicies.CollectionsWriteScope));

        var response = await client.PostAsJsonAsync("/api/collections", new { name = "traced collection" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var server = await host.WaitForServerSpanAsync("POST", "/api/collections");
        var add = Assert.Single(host.SpansInTrace(server.TraceId), s => s.DisplayName == "collections.add");
        Assert.Equal(ActivityStatusCode.Ok, add.Status);
        Assert.NotNull(TracingTestHost.Tag(add, QuotesApiTelemetry.CollectionIdTag));
        // Owner id (a user identifier) and collection name are not tagged.
        Assert.DoesNotContain(add.TagObjects, t => t.Key.Contains("owner", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(add.TagObjects, t => Convert.ToString(t.Value)!.Contains("traced collection", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Writes a log event from inside each EF Core query once a logger is set.</summary>
    private sealed class LoggingCommandInterceptor : DbCommandInterceptor
    {
        public volatile ILogger? Logger;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Logger?.LogWarning("SQL command started");
            return ValueTask.FromResult(result);
        }
    }

    private static async Task<DownstreamServer> StartDownstreamAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.MapGet("/ok", () => Results.Ok());
        app.MapGet("/fail", () => Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
        await app.StartAsync();
        return new DownstreamServer(app);
    }

    private sealed class DownstreamServer(WebApplication app) : IAsyncDisposable
    {
        public Uri BaseAddress { get; } = new(app.Urls.First());

        public ValueTask DisposeAsync() => app.DisposeAsync();
    }
}
