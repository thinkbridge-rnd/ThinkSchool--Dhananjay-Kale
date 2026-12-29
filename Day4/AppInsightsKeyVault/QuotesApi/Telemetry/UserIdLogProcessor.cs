using OpenTelemetry;
using OpenTelemetry.Logs;

namespace QuotesApi.Telemetry;

/// <summary>
/// Adds UserId to every log record written during an authenticated request.
/// Azure Monitor exports log attributes as customDimensions on the traces table
/// (or the exceptions table when the log carries an exception).
/// </summary>
/// <remarks>
/// A processor is used instead of a logging scope so that logs written by
/// UseExceptionHandler, which runs outside the authentication middleware, are
/// enriched too.
/// </remarks>
public sealed class UserIdLogProcessor(IHttpContextAccessor httpContextAccessor)
    : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        var userId = UserTelemetry.GetUserId(httpContextAccessor.HttpContext?.User);

        if (userId is null)
            return;

        var attributes = data.Attributes ?? [];

        // A UserId logged explicitly by the message template takes precedence.
        if (attributes.Any(attribute => attribute.Key == UserTelemetry.UserIdKey))
            return;

        data.Attributes =
            [.. attributes, new(UserTelemetry.UserIdKey, userId)];
    }
}
