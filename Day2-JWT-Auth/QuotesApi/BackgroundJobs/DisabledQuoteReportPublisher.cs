using QuotesApi.Abstractions;

namespace QuotesApi.BackgroundJobs;

/// <summary>Used when report delivery is not configured: sends nothing and logs nothing.</summary>
public sealed class DisabledQuoteReportPublisher : IQuoteReportPublisher
{
    public Task PublishAsync(Guid jobId, int quoteCount, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
