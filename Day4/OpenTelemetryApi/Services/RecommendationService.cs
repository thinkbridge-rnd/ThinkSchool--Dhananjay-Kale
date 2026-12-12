using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using OpenTelemetryApi.Data;

namespace OpenTelemetryApi.Services;

public sealed class RecommendationService(
    AppDbContext db,
    IHttpClientFactory httpClientFactory,
    ActivitySource activitySource,
    ILogger<RecommendationService> logger)
{
    public const string ActivitySourceName = "OpenTelemetryApi.Recommendations";

    public async Task<RecommendationResult> GetRecommendationsAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        using var activity = activitySource.StartActivity("compute-recommendations");

        activity?.SetTag("user.id", userId);

        logger.LogInformation(
            "Computing recommendations for user {UserId}", userId);

        var recommendations = await db.Recommendations
            .Where(item => item.UserId == userId)
            .OrderByDescending(item => item.Score)
            .ToListAsync(cancellationToken);

        string downstreamStatus;

        try
        {
            var client = httpClientFactory.CreateClient("external");
            using var response = await client.GetAsync(
                "https://example.com",
                cancellationToken);

            downstreamStatus = response.StatusCode.ToString();
            activity?.SetTag("downstream.status_code", (int)response.StatusCode);
        }
        catch (HttpRequestException exception)
        {
            downstreamStatus = "Unavailable";
            activity?.SetTag("downstream.error", exception.Message);
            logger.LogWarning(exception, "Downstream HTTP request failed");
        }
        catch (TaskCanceledException exception)
            when (!cancellationToken.IsCancellationRequested)
        {
            downstreamStatus = "Timeout";
            activity?.SetTag("downstream.error", "Timeout");
            logger.LogWarning(exception, "Downstream HTTP request timed out");
        }

        return new RecommendationResult(
            userId,
            recommendations,
            downstreamStatus);
    }
}

public sealed record RecommendationResult(
    string UserId,
    IReadOnlyList<OpenTelemetryApi.Models.RecommendationItem> Recommendations,
    string DownstreamStatus);
