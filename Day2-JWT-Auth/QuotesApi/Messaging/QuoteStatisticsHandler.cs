using QuotesApi.Abstractions.Messaging;
using QuotesApi.Repositories;

namespace QuotesApi.Messaging;

/// <summary>Loads the quote and counts its words and characters.</summary>
public sealed class QuoteStatisticsHandler(IQuoteRepository repository) : IQuoteEventHandler
{
    public const string ConsumerName = "statistics";

    public async Task<string> HandleAsync(QuotePublishedEvent quoteEvent, CancellationToken cancellationToken)
    {
        var quote = await repository.GetByIdAsync(quoteEvent.QuoteId, cancellationToken);

        // Deleted after it was published. Retrying would not bring it back.
        if (quote is null)
        {
            return $"Quote {quoteEvent.QuoteId} no longer exists";
        }

        var words = quote.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return $"Quote {quote.Id}: {words} words, {quote.Text.Length} characters";
    }
}
