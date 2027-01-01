using Microsoft.Extensions.Options;
using QuotesApi.Abstractions;
using QuotesApi.Abstractions.BackgroundJobs;
using QuotesApi.BackgroundJobs;

namespace QuotesApi.Infrastructure;

public static class BackgroundJobsExtensions
{
    public static WebApplicationBuilder AddBackgroundJobs(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<BackgroundJobOptions>()
            .Bind(builder.Configuration.GetSection(BackgroundJobOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddSingleton<
            IOptionsFactory<BackgroundJobOptions>, LastValidBackgroundJobOptionsFactory>();
        builder.Services.AddScoped<
            IOptionsSnapshot<BackgroundJobOptions>, BackgroundJobOptionsSnapshot>();
        builder.Services.AddHostedService<BackgroundJobOptionsChangeLogger>();

        // One queue shared by every request and the worker.
        builder.Services.AddSingleton<IBackgroundTaskQueue>(_ => new BackgroundTaskQueue());

        // Scoped, because it uses the scoped IQuoteRepository.
        builder.Services.AddScoped<IQuoteReportJob, QuoteReportJob>();
        builder.Services.AddQuoteReportDelivery(builder.Configuration);

        builder.Services.AddHostedService<QueuedBackgroundService>();

        return builder;
    }
}
