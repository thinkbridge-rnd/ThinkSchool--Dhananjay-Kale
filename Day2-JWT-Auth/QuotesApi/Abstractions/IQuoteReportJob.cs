using QuotesApi.Abstractions.BackgroundJobs;

namespace QuotesApi.Abstractions;

public interface IQuoteReportJob
{
    /// <summary>The <see cref="BackgroundWorkItem.JobType"/> this job handles.</summary>
    const string JobType = "quote-report";

    Task ExecuteAsync(BackgroundWorkItem workItem, CancellationToken cancellationToken);
}
