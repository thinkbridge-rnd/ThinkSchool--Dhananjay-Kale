using QuotesApi.Abstractions;
using QuotesApi.Abstractions.BackgroundJobs;
using QuotesApi.Repositories;

namespace QuotesApi.BackgroundJobs;

/// <summary>Demonstrates slow work: a simulated delay followed by a quote count.</summary>
public sealed class QuoteReportJob(
    IQuoteRepository repository,
    IQuoteReportPublisher publisher,
    ILogger<QuoteReportJob> logger) : IQuoteReportJob
{
    public static readonly TimeSpan SimulatedWorkDuration = TimeSpan.FromSeconds(5);

    public async Task ExecuteAsync(BackgroundWorkItem workItem, CancellationToken cancellationToken)
    {
        await Task.Delay(SimulatedWorkDuration, cancellationToken);

        var (_, quoteCount) = await repository.GetPageAsync(page: 1, size: 1, cancellationToken);

        // CorrelationId is attached by the worker's log scope.
        logger.LogInformation(
            "Quote report {JobId}: {QuoteCount} quotes", workItem.JobId, quoteCount);

        // After the log, so the count is recorded even when the delivery fails.
        await publisher.PublishAsync(workItem.JobId, quoteCount, cancellationToken);
    }
}
