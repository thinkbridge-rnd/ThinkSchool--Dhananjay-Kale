using System.Diagnostics;
using System.Reflection;

namespace QuotesApi.Diagnostics;

// The single ActivitySource for QuotesApi's own (custom) spans.
// It is registered with the TracerProvider in TelemetryExtensions; when no
// listener is attached (for example tracing disabled), StartActivity returns null
// and every helper below is a no-op.
public static class QuotesApiTelemetry
{
    public const string ActivitySourceName = "QuotesApi";

    public static readonly string Version =
        typeof(QuotesApiTelemetry).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(QuotesApiTelemetry).Assembly.GetName().Version?.ToString()
        ?? "1.0.0";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName, Version);

    // Safe, low-cardinality attribute names used by the custom spans.
    public const string OperationTag = "quotes.operation";
    public const string QuoteIdTag = "quotes.quote_id";
    public const string CollectionIdTag = "quotes.collection_id";
    public const string ResultTag = "quotes.result";
    public const string ResultCountTag = "quotes.result_count";
    public const string ErrorTypeTag = "error.type";
    public const string HttpStatusTag = "http.response.status_code";

    public static Activity? StartOperation(string name, string operation)
    {
        var activity = ActivitySource.StartActivity(name, ActivityKind.Internal);
        activity?.SetTag(OperationTag, operation);
        return activity;
    }
}

public static class ActivityStatusExtensions
{
    // Marks a custom span as successfully completed.
    public static void MarkSucceeded(this Activity? activity, string? result = null)
    {
        if (activity is null)
        {
            return;
        }

        if (result is not null)
        {
            activity.SetTag(QuotesApiTelemetry.ResultTag, result);
        }

        activity.SetStatus(ActivityStatusCode.Ok);
    }

    // Records a failure on a custom span without leaking sensitive data:
    //  - status is Error, with the exception TYPE as description (never the message);
    //  - an "exception" event is added through Activity.AddException (the .NET
    //    API the OpenTelemetry SDK exports as an OTLP span event), but its
    //    exception.message is replaced with a generic text and exception.stacktrace
    //    holds only the stack frames (Exception.ToString() would include the message);
    //  - cancellation is reported as error.type = "cancelled" so it can be told
    //    apart from real faults;
    //  - for downstream HTTP failures the response status code is recorded when known.
    public static void MarkFailed(this Activity? activity, Exception exception)
    {
        if (activity is null)
        {
            return;
        }

        var exceptionType = exception.GetType().FullName ?? exception.GetType().Name;
        var isCancellation = exception is OperationCanceledException;

        activity.SetTag(QuotesApiTelemetry.ErrorTypeTag, isCancellation ? "cancelled" : exceptionType);
        activity.SetTag(QuotesApiTelemetry.ResultTag, isCancellation ? "cancelled" : "error");

        if (exception is HttpRequestException { StatusCode: { } statusCode })
        {
            activity.SetTag(QuotesApiTelemetry.HttpStatusTag, (int)statusCode);
        }

        activity.AddException(exception, new TagList
        {
            { "exception.type", exceptionType },
            { "exception.message", $"{exception.GetType().Name} occurred (message redacted)." },
            { "exception.stacktrace", exception.StackTrace ?? string.Empty }
        });

        activity.SetStatus(
            ActivityStatusCode.Error,
            isCancellation ? "Operation cancelled" : exception.GetType().Name);
    }
}
