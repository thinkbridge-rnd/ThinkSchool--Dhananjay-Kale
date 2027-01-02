using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using QuotesApi.Data;

namespace QuotesApi.Infrastructure;

public static class HealthCheckExtensions
{
    /// <summary>Every health endpoint is at or below this path, which is excluded from tracing.</summary>
    public const string PathPrefix = "/health";

    public const string BasicPath = PathPrefix;
    public const string LivePath = PathPrefix + "/live";
    public const string ReadyPath = PathPrefix + "/ready";

    private const string ReadyTag = "ready";

    /// <summary>
    /// Redis, Service Bus and trace export are not checked: the API keeps working without them.
    /// </summary>
    public static WebApplicationBuilder AddApiHealthChecks(this WebApplicationBuilder builder)
    {
        builder.Services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>(
                "database", tags: [ReadyTag], timeout: TimeSpan.FromSeconds(5));

        return builder;
    }

    /// <summary>
    /// Maps three anonymous endpoints. The basic one always returns the same JSON (200). The live and
    /// ready ones return only "Healthy" (200) or "Unhealthy" (503); the reason is logged, never returned.
    /// </summary>
    public static WebApplication MapHealthEndpoints(this WebApplication app)
    {
        // Says only that the API responds, and which API it is. Uses no dependency, such as the database.
        app.MapGet(BasicPath, () => TypedResults.Ok(new { status = "Healthy", service = "QuotesApi" }))
            .AllowAnonymous();

        // Runs no checks: restarting the API would not repair a database outage.
        app.MapHealthChecks(LivePath, new HealthCheckOptions { Predicate = _ => false })
            .AllowAnonymous();

        app.MapHealthChecks(ReadyPath, new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(ReadyTag)
        }).AllowAnonymous();

        return app;
    }
}

/// <summary>
/// Healthy when SQL Server answers and the database has every migration this build needs.
/// </summary>
internal sealed class DatabaseHealthCheck(ApplicationDbContext dbContext) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        // Checked first: without a connection, every migration would be reported as pending.
        if (!await dbContext.Database.CanConnectAsync(cancellationToken))
        {
            return HealthCheckResult.Unhealthy("The database cannot be reached.");
        }

        var pending = await dbContext.Database.GetPendingMigrationsAsync(cancellationToken);
        var pendingCount = pending.Count();

        return pendingCount == 0
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy($"The database is missing {pendingCount} migration(s).");
    }
}
