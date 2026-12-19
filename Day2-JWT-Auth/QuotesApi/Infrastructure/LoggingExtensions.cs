using QuotesApi.Middleware;
using Serilog;

namespace QuotesApi.Infrastructure;

public static class LoggingExtensions
{
    // Replaces the default logging providers with Serilog, configured from the
    // "Serilog" configuration section. Enrich.FromLogContext() lets properties
    // pushed by CorrelationIdLoggingMiddleware flow into every log event.
    // preserveStaticLogger: the static Log.Logger is left untouched, so each host
    // (including every test host) gets its own independent logger.
    public static WebApplicationBuilder AddSerilogLogging(this WebApplicationBuilder builder)
    {
        builder.Services.AddSerilog(
            (services, configuration) => configuration
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext(),
            preserveStaticLogger: true);

        return builder;
    }

    // Adds request correlation and the Serilog request-completion event
    // ("HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed} ms").
    // Must run first in the pipeline so every later log event, including
    // exception-handler logs and the completion event, carries the CorrelationId.
    // Neither middleware changes the response.
    public static WebApplication UseCorrelatedRequestLogging(this WebApplication app)
    {
        app.UseMiddleware<CorrelationIdLoggingMiddleware>();

        // By default the request-logging middleware writes to the static
        // Log.Logger; route it through this host's Serilog logger instead.
        var hostLogger = app.Services.GetRequiredService<Serilog.ILogger>();
        app.UseSerilogRequestLogging(options => options.Logger = hostLogger);

        return app;
    }
}
