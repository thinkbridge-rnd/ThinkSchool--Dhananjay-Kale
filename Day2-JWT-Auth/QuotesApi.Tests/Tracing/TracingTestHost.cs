using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;
using QuotesApi.Tests.Logging;
using Serilog.Core;

namespace QuotesApi.Tests.Tracing;

// Collects every span that the application's own TracerProvider finishes.
// It is added to the real provider (same sampler, same sources, same
// instrumentation), so what it sees is exactly what an OTLP exporter would
// receive. No collector or Jaeger instance is involved.
public sealed class CollectingProcessor : BaseProcessor<Activity>
{
    private readonly ConcurrentQueue<Activity> _spans = new();

    public IReadOnlyList<Activity> Spans => _spans.ToArray();

    public override void OnEnd(Activity data) => _spans.Enqueue(data);
}

// Throws from inside EF Core (after the custom span has started) once enabled.
// Disabled during startup so migrations and seeding run normally.
public sealed class FailingCommandInterceptor : DbCommandInterceptor
{
    public const string SensitiveMessage = "SECRET-connection-detail-should-not-leak";

    public volatile bool Enabled;

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default) =>
        Enabled ? throw new SimulatedDatabaseException(SensitiveMessage) : ValueTask.FromResult(result);

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result,
        CancellationToken cancellationToken = default) =>
        Enabled ? throw new SimulatedDatabaseException(SensitiveMessage) : ValueTask.FromResult(result);
}

public sealed class SimulatedDatabaseException(string message) : Exception(message);

public sealed class TracingTestHost : IDisposable
{
    private readonly CustomWebApplicationFactory _baseFactory;

    public CollectingProcessor Processor { get; } = new();

    public InMemoryLogSink Sink { get; } = new();

    public WebApplicationFactory<global::Program> Factory { get; }

    public TracingTestHost(
        MsSqlContainerFixture sqlServer,
        IDictionary<string, string?>? settings = null,
        DbCommandInterceptor? interceptor = null)
    {
        _baseFactory = new CustomWebApplicationFactory(sqlServer)
        {
            CommandInterceptor = interceptor
        };

        Factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            // Default: no OTLP endpoint, so tests never try to reach a collector.
            // The standard OTEL_* variables are blanked too, so a machine-level
            // OTEL_EXPORTER_OTLP_ENDPOINT cannot change test behaviour.
            builder.UseSetting("OpenTelemetry:Otlp:Endpoint", string.Empty);
            builder.UseSetting("OpenTelemetry:Otlp:Protocol", string.Empty);
            builder.UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", string.Empty);
            builder.UseSetting("OTEL_EXPORTER_OTLP_PROTOCOL", string.Empty);
            foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ILogEventSink>(Sink);
                services.ConfigureOpenTelemetryTracerProvider(
                    tracing => tracing.AddProcessor(Processor));
            });
        });
    }

    // Server spans end slightly after the response reaches the test client,
    // so wait (bounded) for the expected span instead of sleeping.
    public async Task<Activity> WaitForSpanAsync(Func<Activity, bool> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var match = Processor.Spans.LastOrDefault(predicate);
            if (match is not null)
            {
                return match;
            }

            await Task.Delay(20);
        }

        throw new Xunit.Sdk.XunitException(
            "Expected span was not recorded. Recorded spans: " +
            string.Join(", ", Processor.Spans.Select(s => $"{s.Source.Name}:{s.DisplayName}")));
    }

    public Task<Activity> WaitForServerSpanAsync(string method, string path) =>
        WaitForSpanAsync(span =>
            span.Kind == ActivityKind.Server
            && Tag(span, "http.request.method") == method
            && Tag(span, "url.path") == path);

    public IReadOnlyList<Activity> SpansInTrace(ActivityTraceId traceId) =>
        Processor.Spans.Where(span => span.TraceId == traceId).ToList();

    public static string? Tag(Activity span, string key) =>
        span.GetTagItem(key) is { } value ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) : null;

    public void Dispose()
    {
        Factory.Dispose();
        _baseFactory.Dispose();
    }
}
