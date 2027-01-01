namespace QuotesApi.Abstractions;

/// <summary>Delivers finished quote reports to an external receiver.</summary>
public interface IQuoteReportPublisher
{
    /// <summary>
    /// Delivers one report. The job ID identifies it, so a repeated delivery must replace the
    /// earlier one instead of adding another. Throws when the report could not be delivered.
    /// </summary>
    Task PublishAsync(Guid jobId, int quoteCount, CancellationToken cancellationToken);
}
