using QuotesApi.Abstractions;
using QuotesApi.Abstractions.BackgroundJobs;
using QuotesApi.BackgroundJobs;

namespace QuotesApi.Infrastructure;

public static class BackgroundJobsExtensions
{
    public static WebApplicationBuilder AddBackgroundJobs(this WebApplicationBuilder builder)
    {
        // One queue shared by every request and the worker.
        builder.Services.AddSingleton<IBackgroundTaskQueue>(_ => new BackgroundTaskQueue());

        // Scoped, because it uses the scoped IQuoteRepository.
        builder.Services.AddScoped<IQuoteReportJob, QuoteReportJob>();

        builder.Services.AddHostedService<QueuedBackgroundService>();

        return builder;
    }
}
