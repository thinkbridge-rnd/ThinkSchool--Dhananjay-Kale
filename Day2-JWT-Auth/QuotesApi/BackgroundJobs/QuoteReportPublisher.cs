using System.Net.Http.Json;
using QuotesApi.Abstractions;

namespace QuotesApi.BackgroundJobs;

/// <summary>
/// Sends each report with PUT to reports/{jobId}. Every retry repeats the same URL and body,
/// so a receiver that stores one report per job ID ends up with one report, even when it had
/// already stored the report and only its response was lost.
/// </summary>
public sealed class QuoteReportPublisher(HttpClient httpClient) : IQuoteReportPublisher
{
    public async Task PublishAsync(Guid jobId, int quoteCount, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"reports/{jobId}")
        {
            Content = JsonContent.Create(new QuoteReport(jobId, quoteCount))
        };

        // Only the status matters. Not reading the body means a stalled one cannot block the worker.
        using var response = await httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        response.EnsureSuccessStatusCode();
    }

    private sealed record QuoteReport(Guid JobId, int QuoteCount);
}
