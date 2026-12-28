using Microsoft.AspNetCore.Http.Features;
using OpenTelemetry.Logs;

namespace QuotesApi.Telemetry;

public static class UserTelemetryExtensions
{
    /// <summary>
    /// Registers log enrichment. Call before UseAzureMonitor: processors run in
    /// registration order, so UserId must be added before the exporter runs.
    /// </summary>
    public static IServiceCollection AddUserTelemetry(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();

        services.ConfigureOpenTelemetryLoggerProvider((provider, logging) =>
            logging.AddProcessor(new UserIdLogProcessor(
                provider.GetRequiredService<IHttpContextAccessor>())));

        return services;
    }

    /// <summary>
    /// Tags the request span with UserId (requests table customDimensions).
    /// Call after UseAuthentication, and before UseAuthorization so that
    /// authenticated requests rejected with 403 are tagged as well.
    /// </summary>
    public static IApplicationBuilder UseUserTelemetry(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            var userId = UserTelemetry.GetUserId(context.User);

            if (userId is not null)
            {
                context.Features.Get<IHttpActivityFeature>()?.Activity
                    .SetTag(UserTelemetry.UserIdKey, userId);
            }

            return next(context);
        });
}
