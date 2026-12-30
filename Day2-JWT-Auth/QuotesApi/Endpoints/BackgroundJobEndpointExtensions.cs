using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using QuotesApi.Abstractions;
using QuotesApi.Abstractions.BackgroundJobs;
using QuotesApi.Auth;
using QuotesApi.BackgroundJobs;
using QuotesApi.Contracts;

namespace QuotesApi.Endpoints;

public static class BackgroundJobEndpointExtensions
{
    public const string QueuedStatus = "Queued";

    public static WebApplication MapBackgroundJobEndpoints(this WebApplication app)
    {
        var jobs = app.MapGroup("/api/background-jobs")
            .WithTags("Background jobs")
            .RequireAuthorization(ApiPolicies.QuotesWrite);

        jobs.MapPost("/quote-report", Results<Accepted<BackgroundJobAcceptedResponse>, ProblemHttpResult> (
            HttpContext httpContext,
            IBackgroundTaskQueue queue,
            IOptionsSnapshot<BackgroundJobOptions> options) =>
        {
            var workItem = new BackgroundWorkItem(
                Guid.NewGuid(),
                IQuoteReportJob.JobType,
                httpContext.TraceIdentifier);

            // Returned explicitly: ApiExceptionHandler would turn an
            // InvalidOperationException into a 400.
            if (!queue.TryEnqueue(workItem))
            {
                httpContext.Response.Headers.RetryAfter =
                    options.Value.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);

                return TypedResults.Problem(
                    title: "Background queue unavailable.",
                    detail: "The background queue is full or shutting down. Try again later.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            return TypedResults.Accepted(
                (string?)null,
                new BackgroundJobAcceptedResponse(workItem.JobId, QueuedStatus));
        })
        .WithName("QueueQuoteReport")
        .WithSummary("Queue a quote report to run in the background")
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return app;
    }
}
