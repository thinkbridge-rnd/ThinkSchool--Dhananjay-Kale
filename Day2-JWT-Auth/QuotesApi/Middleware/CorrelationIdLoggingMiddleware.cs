using Serilog.Context;

namespace QuotesApi.Middleware;

// Pushes HttpContext.TraceIdentifier into the Serilog LogContext as
// "CorrelationId" for the duration of the request.
//
// The property is deliberately NOT named "TraceId": Serilog reserves {TraceId}
// for the W3C Activity trace id, which is a different value from
// HttpContext.TraceIdentifier.
//
// The middleware does not touch the response (no headers, no body) and does not
// catch exceptions; the LogContext scope is disposed even when the rest of the
// pipeline throws.
public sealed class CorrelationIdLoggingMiddleware(
    RequestDelegate next,
    ILogger<CorrelationIdLoggingMiddleware> logger)
{
    public const string CorrelationIdPropertyName = "CorrelationId";

    public async Task InvokeAsync(HttpContext context)
    {
        using (LogContext.PushProperty(CorrelationIdPropertyName, context.TraceIdentifier))
        {
            logger.LogInformation(
                "Handling {RequestMethod} {RequestPath}",
                context.Request.Method,
                context.Request.Path);

            await next(context);
        }
    }
}
