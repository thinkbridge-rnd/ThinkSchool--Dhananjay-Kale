using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using QuotesApi.Data;
using QuotesApi.Diagnostics;
using QuotesApi.Repositories;

namespace QuotesApi.Infrastructure;

// Effective OTLP export settings, resolved once at startup from configuration.
// Registered as a singleton so it can be logged and asserted in tests.
public sealed record TracingExportStatus(
    bool Enabled,
    Uri? Endpoint,
    OtlpExportProtocol Protocol,
    string Reason,
    bool Misconfigured = false);

public static class TelemetryExtensions
{
    public const string SectionName = "OpenTelemetry";
    public const string DefaultServiceName = "QuotesApi";

    // Configuration keys (environment variables use "__" instead of ":",
    // e.g. OpenTelemetry__Otlp__Endpoint=http://localhost:4317).
    public const string ServiceNameKey = "OpenTelemetry:ServiceName";
    public const string OtlpEndpointKey = "OpenTelemetry:Otlp:Endpoint";
    public const string OtlpProtocolKey = "OpenTelemetry:Otlp:Protocol";

    // Standard OpenTelemetry SDK environment variables, honoured as a fallback.
    public const string StandardEndpointVariable = "OTEL_EXPORTER_OTLP_ENDPOINT";
    public const string StandardProtocolVariable = "OTEL_EXPORTER_OTLP_PROTOCOL";

    // Adds OpenTelemetry distributed tracing to the existing QuotesApi host:
    //  - ASP.NET Core server spans (OpenAPI document and health requests filtered out),
    //  - EF Core client spans (parameterised SQL only, parameter values never recorded),
    //  - HttpClient client spans (query strings redacted by the instrumentation),
    //  - custom spans from the "QuotesApi" ActivitySource (repository decorators).
    // Serilog needs no extra wiring: Serilog 4 stamps every LogEvent with
    // Activity.Current's TraceId/SpanId, and these are the very activities that
    // the TracerProvider samples and exports.
    //
    // OTLP export is enabled only when an endpoint is configured and valid;
    // otherwise spans are still created (log correlation keeps working) but are
    // not exported, and the reason is logged at startup. The app never fails to
    // start because of tracing configuration.
    //
    // Must be called after AddInfrastructure, because it decorates the
    // repositories that AddInfrastructure registers.
    public static WebApplicationBuilder AddOpenTelemetryTracing(this WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        var serviceName = string.IsNullOrWhiteSpace(configuration[ServiceNameKey])
            ? DefaultServiceName
            : configuration[ServiceNameKey]!;

        var exportStatus = ResolveOtlpExport(configuration);
        builder.Services.AddSingleton(exportStatus);
        builder.Services.AddHostedService<TracingStartupLogger>();

        Decorate<IQuoteRepository>(builder.Services, inner => new TracingQuoteRepository(inner));
        Decorate<ICollectionRepository>(builder.Services, inner => new TracingCollectionRepository(inner));

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName, serviceVersion: QuotesApiTelemetry.Version)
                .AddAttributes(
                [
                    new KeyValuePair<string, object>(
                        "deployment.environment.name", builder.Environment.EnvironmentName)
                ]))
            .WithTracing(tracing =>
            {
                tracing
                    .AddSource(QuotesApiTelemetry.ActivitySourceName)
                    .AddAspNetCoreInstrumentation(options =>
                    {
                        // Exception details are not attached to server spans; the
                        // exception handler logs them (with the same TraceId) instead.
                        options.RecordException = false;
                        options.Filter = context =>
                            !context.Request.Path.StartsWithSegments("/openapi")
                            && !context.Request.Path.StartsWithSegments(HealthCheckExtensions.PathPrefix);
                    })
                    .AddHttpClientInstrumentation(options => options.RecordException = false)
                    // Query parameter values are not captured: the instrumentation's
                    // parameter capture is off by default and is not enabled here.
                    .AddEntityFrameworkCoreInstrumentation();

                if (exportStatus.Enabled)
                {
                    tracing.AddOtlpExporter(options =>
                    {
                        options.Endpoint = exportStatus.Endpoint!;
                        options.Protocol = exportStatus.Protocol;
                    });
                }
            });

        return builder;
    }

    // Adds to the ApplicationDbContext options that AddInfrastructure registers. The SQL
    // Server provider and connection string stay as they are.
    public static WebApplicationBuilder AddSqlCommandCounter(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<SqlCommandCounter>();
        builder.Services.ConfigureDbContext<ApplicationDbContext>((provider, options) =>
            options.AddInterceptors(provider.GetRequiredService<SqlCommandCounter>()));

        return builder;
    }

    public static TracingExportStatus ResolveOtlpExport(IConfiguration configuration)
    {
        var rawProtocol = FirstNonEmpty(configuration[OtlpProtocolKey], configuration[StandardProtocolVariable]);
        OtlpExportProtocol protocol;
        if (rawProtocol is null || rawProtocol.Equals("grpc", StringComparison.OrdinalIgnoreCase))
        {
            protocol = OtlpExportProtocol.Grpc;
        }
        else if (rawProtocol.Equals("http/protobuf", StringComparison.OrdinalIgnoreCase)
                 || rawProtocol.Equals("HttpProtobuf", StringComparison.OrdinalIgnoreCase))
        {
            protocol = OtlpExportProtocol.HttpProtobuf;
        }
        else
        {
            return new TracingExportStatus(false, null, OtlpExportProtocol.Grpc,
                "OTLP protocol is not supported (use 'grpc' or 'http/protobuf'); export disabled.",
                Misconfigured: true);
        }

        var rawEndpoint = FirstNonEmpty(configuration[OtlpEndpointKey], configuration[StandardEndpointVariable]);
        if (rawEndpoint is null)
        {
            return new TracingExportStatus(false, null, protocol,
                "No OTLP endpoint configured; spans are created but not exported.");
        }

        if (!Uri.TryCreate(rawEndpoint, UriKind.Absolute, out var endpoint)
            || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
        {
            return new TracingExportStatus(false, null, protocol,
                "OTLP endpoint is not a valid absolute http(s) URI; export disabled.",
                Misconfigured: true);
        }

        // With http/protobuf, an endpoint set in code is used as-is, so the
        // traces path must be appended when only a base address was given.
        if (protocol == OtlpExportProtocol.HttpProtobuf && endpoint.AbsolutePath is "/" or "")
        {
            endpoint = new Uri(endpoint, "v1/traces");
        }

        return new TracingExportStatus(true, endpoint, protocol, "OTLP export enabled.");
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    // Replaces the last registration of TService with a decorator around the
    // originally registered implementation, keeping the original lifetime.
    private static void Decorate<TService>(
        IServiceCollection services,
        Func<TService, TService> decorate)
        where TService : class
    {
        var descriptor = services.LastOrDefault(d => d.ServiceType == typeof(TService));
        if (descriptor?.ImplementationType is not { } implementationType)
        {
            return;
        }

        services.Remove(descriptor);
        services.Add(new ServiceDescriptor(implementationType, implementationType, descriptor.Lifetime));
        services.Add(new ServiceDescriptor(
            typeof(TService),
            provider => decorate((TService)provider.GetRequiredService(implementationType)),
            descriptor.Lifetime));
    }
}

// Logs the effective tracing export configuration once at startup. Only the
// scheme, host and port of the endpoint are logged (never user info or query).
internal sealed class TracingStartupLogger(
    TracingExportStatus status,
    ILogger<TracingStartupLogger> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (status.Enabled)
        {
            logger.LogInformation(
                "OpenTelemetry tracing: exporting spans via OTLP {Protocol} to {OtlpEndpoint}",
                status.Protocol,
                SafeEndpoint(status.Endpoint!));
        }
        else if (status.Misconfigured)
        {
            logger.LogWarning("OpenTelemetry tracing: {Reason}", status.Reason);
        }
        else
        {
            logger.LogInformation("OpenTelemetry tracing: {Reason}", status.Reason);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // Uri.GetLeftPart(UriPartial.Authority) would keep "user:password@", so the
    // logged value is rebuilt from scheme, host and port only.
    internal static string SafeEndpoint(Uri endpoint) =>
        $"{endpoint.Scheme}://{endpoint.Host}:{endpoint.Port}";
}
