using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Endpoints;
using QuotesApi.Middleware;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Extensions.Logging;

namespace QuotesApi.Tests.Logging;

[Collection("SQL Server collection")]
public sealed class SerilogCorrelationTests(MsSqlContainerFixture sqlServer)
{
    private const string CorrelationId = CorrelationIdLoggingMiddleware.CorrelationIdPropertyName;
    private const string EfCommandCategory = "Microsoft.EntityFrameworkCore.Database.Command";

    // ---------- integration tests (real pipeline, real Serilog configuration) ----------

    [Fact]
    public async Task SuccessfulRequest_AllApplicationLogs_CarryExactHttpContextTraceIdentifier()
    {
        using var host = new LoggingTestHost(sqlServer);
        var client = host.Factory.CreateClient();

        var response = await client.GetAsync("/api/quotes");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var traceIdentifier = host.TraceIdentifierFor("GET", "/api/quotes");
        Assert.False(string.IsNullOrWhiteSpace(traceIdentifier));

        var requestEvents = host.EventsWithCorrelationId(traceIdentifier);
        Assert.Contains(requestEvents, e =>
            InMemoryLogSink.SourceContext(e) == typeof(CorrelationIdLoggingMiddleware).FullName);
        Assert.Contains(requestEvents, IsRequestCompletion);

        // Every application / request-logging event for this request carries the
        // exact HttpContext.TraceIdentifier value.
        var appEvents = host.Sink.Events
            .Where(e => e.Timestamp >= requestEvents.Min(r => r.Timestamp))
            .Where(e => IsApplicationOrRequestLogging(e))
            .ToList();
        Assert.NotEmpty(appEvents);
        Assert.All(appEvents, e => Assert.Equal(traceIdentifier, InMemoryLogSink.GetString(e, CorrelationId)));
    }

    [Fact]
    public async Task CorrelationId_IsHttpContextTraceIdentifier_NotActivityTraceId()
    {
        using var host = new LoggingTestHost(sqlServer);
        var client = host.Factory.CreateClient();

        await client.GetAsync("/api/quotes");

        var traceIdentifier = host.TraceIdentifierFor("GET", "/api/quotes");
        var events = host.EventsWithCorrelationId(traceIdentifier);
        Assert.NotEmpty(events);

        // Serilog's built-in {TraceId} is the W3C Activity trace id; it must exist
        // and must be a different value from the CorrelationId we push.
        Assert.All(events, e =>
        {
            Assert.NotNull(e.TraceId);
            Assert.NotEqual(e.TraceId!.Value.ToHexString(), InMemoryLogSink.GetString(e, CorrelationId));
        });
        Assert.Equal(traceIdentifier, host.ServerTraceIdentifiers.Single(r => r.Path == "/api/quotes").TraceIdentifier);
    }

    [Fact]
    public async Task TwoRequests_GetDistinctCorrelationIds_AndDoNotShareEvents()
    {
        using var host = new LoggingTestHost(sqlServer);
        var client = host.Factory.CreateClient();

        await client.GetAsync("/api/quotes?page=1");
        await client.GetAsync("/api/quotes/999999");

        var first = host.TraceIdentifierFor("GET", "/api/quotes");
        var second = host.TraceIdentifierFor("GET", "/api/quotes/999999");
        Assert.NotEqual(first, second);

        var firstEvents = host.EventsWithCorrelationId(first);
        var secondEvents = host.EventsWithCorrelationId(second);
        Assert.NotEmpty(firstEvents);
        Assert.NotEmpty(secondEvents);
        Assert.Empty(firstEvents.Intersect(secondEvents));
        Assert.Contains(secondEvents, e => IsRequestCompletion(e) && InMemoryLogSink.GetString(e, "StatusCode") == "404");
    }

    [Fact]
    public async Task LogsOutsideRequests_HaveNoCorrelationId()
    {
        using var host = new LoggingTestHost(sqlServer);
        var client = host.Factory.CreateClient();
        await client.GetAsync("/api/quotes");

        // Startup logs (migrations, seeding, hosting) happen outside any request.
        var hostLogger = host.Factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger("QuotesApi.Tests.OutsideRequest");
        hostLogger.LogInformation("Outside of any request");

        var outside = Assert.Single(host.Sink.Events, e => InMemoryLogSink.SourceContext(e) == "QuotesApi.Tests.OutsideRequest");
        Assert.False(outside.Properties.ContainsKey(CorrelationId));
    }

    [Fact]
    public async Task SuccessfulPost_ProducesAtLeastFiveMeaningfulStructuredLogs()
    {
        using var host = new LoggingTestHost(sqlServer);
        var client = await host.Factory.CreateAuthenticatedClientAsync();

        var response = await client.PostAsJsonAsync("/api/quotes",
            new { author = "Maya Angelou", text = "Nothing will work unless you do." });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var quoteId = body.RootElement.GetProperty("id").GetInt32().ToString();

        var traceIdentifier = host.TraceIdentifierFor("POST", "/api/quotes");
        var meaningful = host.EventsWithCorrelationId(traceIdentifier)
            .Where(e => e.Level >= LogEventLevel.Information)
            .Where(IsApplicationOrRequestLogging)
            .ToList();

        Assert.True(meaningful.Count >= 5,
            $"Expected at least 5 structured log entries, got {meaningful.Count}: " +
            string.Join(" | ", meaningful.Select(e => e.MessageTemplate.Text)));
        Assert.DoesNotContain(meaningful, e => e.Level >= LogEventLevel.Warning);

        var templates = meaningful.Select(e => e.MessageTemplate.Text).ToList();
        Assert.Contains("Handling {RequestMethod} {RequestPath}", templates);
        Assert.Contains("Received create-quote request", templates);
        Assert.Contains("Quote passed domain validation", templates);
        Assert.Contains("Quote {QuoteId} created", templates);

        // QuoteId is a structured property, not interpolated text.
        Assert.Contains(meaningful, e => e.MessageTemplate.Text == "Quote {QuoteId} created"
            && InMemoryLogSink.GetString(e, "QuoteId") == quoteId);

        var completion = Assert.Single(meaningful, IsRequestCompletion);
        Assert.Equal("POST", InMemoryLogSink.GetString(completion, "RequestMethod"));
        Assert.Equal("/api/quotes", InMemoryLogSink.GetString(completion, "RequestPath"));
        Assert.Equal("201", InMemoryLogSink.GetString(completion, "StatusCode"));
    }

    [Fact]
    public async Task InvalidPost_LogsFieldOnly_AndStillReturnsValidationProblem()
    {
        using var host = new LoggingTestHost(sqlServer);
        var client = await host.Factory.CreateAuthenticatedClientAsync();

        var response = await client.PostAsJsonAsync("/api/quotes",
            // Passes the request DataAnnotations (length 1-200) but fails the domain
            // rule "must contain at least one letter or digit", so the handler runs.
            new { author = "...", text = "Secret-ish quote body 7c1f" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var traceIdentifier = host.TraceIdentifierFor("POST", "/api/quotes");
        var warning = Assert.Single(host.EventsWithCorrelationId(traceIdentifier),
            e => InMemoryLogSink.SourceContext(e) == QuoteEndpointExtensions.CreateQuoteLoggerCategory
                 && e.Level == LogEventLevel.Warning);
        Assert.Equal("Author", InMemoryLogSink.GetString(warning, "Field"));
        Assert.DoesNotContain("7c1f", warning.RenderMessage());
    }

    [Fact]
    public async Task Logs_DoNotContainPasswordsTokensOrQuoteText()
    {
        using var host = new LoggingTestHost(sqlServer);
        var client = host.Factory.CreateClient();

        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = AuthTestHelpers.TestEmail, password = AuthTestHelpers.TestPassword });
        login.EnsureSuccessStatusCode();
        using var loginBody = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        var accessToken = loginBody.RootElement.GetProperty("access_token").GetString()!;
        var refreshToken = loginBody.RootElement.GetProperty("refresh_token").GetString()!;

        var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });
        refresh.EnsureSuccessStatusCode();
        using var refreshBody = JsonDocument.Parse(await refresh.Content.ReadAsStringAsync());
        var rotatedAccessToken = refreshBody.RootElement.GetProperty("access_token").GetString()!;
        var rotatedRefreshToken = refreshBody.RootElement.GetProperty("refresh_token").GetString()!;

        // Reuse of the old refresh token triggers the existing security warning.
        var reuse = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);

        const string quoteText = "Unique-quote-text-9b2e4d never to be logged.";
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var created = await client.PostAsJsonAsync("/api/quotes", new { author = "Logging Tester", text = quoteText });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var forbidden = new[]
        {
            AuthTestHelpers.TestPassword, accessToken, refreshToken,
            rotatedAccessToken, rotatedRefreshToken, quoteText, "9b2e4d"
        };

        Assert.NotEmpty(host.Sink.Events);
        foreach (var logEvent in host.Sink.Events)
        {
            var rendered = logEvent.RenderMessage() + " " +
                string.Join(" ", logEvent.Properties.Select(p => $"{p.Key}={p.Value}")) + " " +
                logEvent.Exception;
            foreach (var secret in forbidden)
            {
                Assert.DoesNotContain(secret, rendered);
            }
        }
    }

    [Fact]
    public async Task RefreshTokenReuse_LogsSecurityEventWithUserAndFamily()
    {
        using var host = new LoggingTestHost(sqlServer);
        var client = host.Factory.CreateClient();

        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = AuthTestHelpers.TestEmail, password = AuthTestHelpers.TestPassword });
        login.EnsureSuccessStatusCode();
        using var loginBody = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        var refreshToken = loginBody.RootElement.GetProperty("refresh_token").GetString()!;

        var rotation = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });
        rotation.EnsureSuccessStatusCode();

        // No security event for a normal rotation.
        Assert.DoesNotContain(host.Sink.Events, IsRefreshTokenSecurityEvent);

        var reuse = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);

        int userId;
        Guid familyId;
        await using (var scope = host.Factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var reused = await dbContext.RefreshTokens.AsNoTracking()
                .SingleAsync(token => token.Token == TokenService.HashRefreshToken(refreshToken));
            userId = reused.UserId;
            familyId = reused.FamilyId;
        }

        var securityEvent = Assert.Single(host.Sink.Events, IsRefreshTokenSecurityEvent);
        Assert.Equal(LogEventLevel.Warning, securityEvent.Level);
        Assert.StartsWith("SECURITY EVENT: Refresh token reuse detected.", securityEvent.RenderMessage());
        Assert.Equal(userId.ToString(), InMemoryLogSink.GetString(securityEvent, "UserId"));
        Assert.Equal(familyId.ToString(), InMemoryLogSink.GetString(securityEvent, "FamilyId"));

        // The event carries the request's correlation id, so it can be traced to the request.
        Assert.Equal(
            host.TraceIdentifierFor("POST", "/api/auth/refresh"),
            InMemoryLogSink.GetString(securityEvent, CorrelationId));

        var eventId = Assert.IsType<StructureValue>(securityEvent.Properties["EventId"]);
        Assert.Contains(eventId.Properties, p =>
            p.Name == "Id" &&
            p.Value is ScalarValue { Value: int id } &&
            id == AuthEndpointExtensions.RefreshTokenReuseDetected.Id);

        // The event identifies the session without leaking the token or its hash.
        var rendered = securityEvent.RenderMessage() + " " +
            string.Join(" ", securityEvent.Properties.Select(p => $"{p.Key}={p.Value}"));
        Assert.DoesNotContain(refreshToken, rendered);
        Assert.DoesNotContain(TokenService.HashRefreshToken(refreshToken), rendered);
    }

    private static bool IsRefreshTokenSecurityEvent(LogEvent logEvent) =>
        InMemoryLogSink.SourceContext(logEvent) == AuthEndpointExtensions.SecurityLogCategory;

    [Fact]
    public async Task Development_EmitsEfCoreSqlAtDebug_WithCorrelationId()
    {
        using var host = new LoggingTestHost(sqlServer); // WebApplicationFactory defaults to Development.
        var client = host.Factory.CreateClient();

        await client.GetAsync("/api/quotes");

        var traceIdentifier = host.TraceIdentifierFor("GET", "/api/quotes");
        Assert.Contains(host.EventsWithCorrelationId(traceIdentifier), e =>
            InMemoryLogSink.SourceContext(e) == EfCommandCategory && e.Level == LogEventLevel.Debug);
    }

    [Fact]
    public async Task Production_DoesNotEmitEfCoreSqlDebugLogs()
    {
        using var host = new LoggingTestHost(sqlServer, "Production");
        var client = host.Factory.CreateClient();

        var response = await client.GetAsync("/api/quotes");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var traceIdentifier = host.TraceIdentifierFor("GET", "/api/quotes");
        Assert.Contains(host.EventsWithCorrelationId(traceIdentifier), IsRequestCompletion);
        Assert.DoesNotContain(host.Sink.Events, e =>
            InMemoryLogSink.SourceContext(e) == EfCommandCategory && e.Level <= LogEventLevel.Debug);
    }

    // ---------- middleware unit tests (scope applied and disposed) ----------

    [Fact]
    public async Task Middleware_PushesTraceIdentifierInsideScope_AndRemovesItAfterwards()
    {
        var (sink, serilogLogger, middlewareLogger) = CreateUnitLoggers();
        var context = new DefaultHttpContext { TraceIdentifier = "unit-trace-identifier-1" };

        var middleware = new CorrelationIdLoggingMiddleware(_ =>
        {
            serilogLogger.Information("Inside pipeline");
            return Task.CompletedTask;
        }, middlewareLogger);

        await middleware.InvokeAsync(context);
        serilogLogger.Information("After pipeline");

        Assert.Equal("unit-trace-identifier-1", InMemoryLogSink.GetString(
            sink.Events.Single(e => e.MessageTemplate.Text == "Inside pipeline"), CorrelationId));
        Assert.Equal("unit-trace-identifier-1", InMemoryLogSink.GetString(
            sink.Events.Single(e => e.MessageTemplate.Text == "Handling {RequestMethod} {RequestPath}"), CorrelationId));
        Assert.False(sink.Events.Single(e => e.MessageTemplate.Text == "After pipeline")
            .Properties.ContainsKey(CorrelationId));
    }

    [Fact]
    public async Task Middleware_DisposesScope_AndRethrows_WhenNextThrows()
    {
        var (sink, serilogLogger, middlewareLogger) = CreateUnitLoggers();
        var context = new DefaultHttpContext { TraceIdentifier = "unit-trace-identifier-2" };
        var thrown = new InvalidOperationException("boom");

        var middleware = new CorrelationIdLoggingMiddleware(_ =>
        {
            serilogLogger.Information("Before failure");
            throw thrown;
        }, middlewareLogger);

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => middleware.InvokeAsync(context));
        serilogLogger.Information("After failure");

        Assert.Same(thrown, actual);
        Assert.Equal("unit-trace-identifier-2", InMemoryLogSink.GetString(
            sink.Events.Single(e => e.MessageTemplate.Text == "Before failure"), CorrelationId));
        Assert.False(sink.Events.Single(e => e.MessageTemplate.Text == "After failure")
            .Properties.ContainsKey(CorrelationId));
        Assert.False(context.Response.Headers.Any());
    }

    [Fact]
    public async Task Middleware_DoesNotChangeResponse()
    {
        var (_, _, middlewareLogger) = CreateUnitLoggers();
        var context = new DefaultHttpContext();
        var middleware = new CorrelationIdLoggingMiddleware(ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status201Created;
            return Task.CompletedTask;
        }, middlewareLogger);

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status201Created, context.Response.StatusCode);
        Assert.Empty(context.Response.Headers);
    }

    // ---------- helpers ----------

    private static bool IsRequestCompletion(LogEvent e) =>
        InMemoryLogSink.SourceContext(e) == "Serilog.AspNetCore.RequestLoggingMiddleware";

    private static bool IsApplicationOrRequestLogging(LogEvent e)
    {
        var source = InMemoryLogSink.SourceContext(e) ?? string.Empty;
        return source.StartsWith("QuotesApi", StringComparison.Ordinal)
            || source == "Serilog.AspNetCore.RequestLoggingMiddleware";
    }

    private static (InMemoryLogSink Sink, Serilog.ILogger SerilogLogger, ILogger<CorrelationIdLoggingMiddleware> MiddlewareLogger)
        CreateUnitLoggers()
    {
        var sink = new InMemoryLogSink();
        var serilogLogger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .Enrich.FromLogContext()
            .WriteTo.Sink(sink)
            .CreateLogger();
        var factory = new SerilogLoggerFactory(serilogLogger);
        return (sink, serilogLogger, new Logger<CorrelationIdLoggingMiddleware>(factory));
    }

    // Wraps the existing CustomWebApplicationFactory and adds, for
    // tests only: an in-memory Serilog sink (picked up by ReadFrom.Services) and a
    // startup filter that records HttpContext.TraceIdentifier on the server, so
    // no production response header is needed.
    private sealed class LoggingTestHost : IDisposable
    {
        private readonly CustomWebApplicationFactory _baseFactory;

        public InMemoryLogSink Sink { get; } = new();

        public ConcurrentQueue<(string Method, string Path, string TraceIdentifier)> ServerTraceIdentifiers { get; } = new();

        public WebApplicationFactory<global::Program> Factory { get; }

        public LoggingTestHost(MsSqlContainerFixture sqlServer, string? environment = null)
        {
            _baseFactory = new CustomWebApplicationFactory(sqlServer);
            Factory = _baseFactory.WithWebHostBuilder(builder =>
            {
                if (environment is not null)
                {
                    builder.UseEnvironment(environment);
                }

                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<ILogEventSink>(Sink);
                    services.AddSingleton<IStartupFilter>(new TraceIdentifierRecorder(ServerTraceIdentifiers));
                });
            });
        }

        public string TraceIdentifierFor(string method, string path) =>
            ServerTraceIdentifiers.Last(r => r.Method == method && r.Path == path).TraceIdentifier;

        public IReadOnlyList<LogEvent> EventsWithCorrelationId(string traceIdentifier) =>
            Sink.Events.Where(e => InMemoryLogSink.GetString(e, CorrelationId) == traceIdentifier).ToList();

        public void Dispose()
        {
            Factory.Dispose();
            _baseFactory.Dispose();
        }
    }

    private sealed class TraceIdentifierRecorder(
        ConcurrentQueue<(string Method, string Path, string TraceIdentifier)> records) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                records.Enqueue((context.Request.Method, context.Request.Path.Value ?? string.Empty, context.TraceIdentifier));
                await nextMiddleware(context);
            });
            next(app);
        };
    }
}
