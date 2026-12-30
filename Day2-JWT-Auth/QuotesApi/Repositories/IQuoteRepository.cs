using QuotesApi.Models;

namespace QuotesApi.Repositories;

public interface IQuoteRepository
{
    Task<(IReadOnlyList<Quote> Items, int TotalCount)> GetPageAsync(
        int page, int size, CancellationToken cancellationToken);

    Task<Quote?> GetByIdAsync(int id, CancellationToken cancellationToken);

    /// <summary>
    /// Saves the quote and its QuotePublished outbox message in one transaction. The event
    /// is not sent here. <paramref name="correlationId"/> identifies the request.
    /// </summary>
    Task<Quote> CreateAsync(Quote quote, string correlationId, CancellationToken cancellationToken);

    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken);

    /// <summary>Changes the author of a quote. Returns null when the quote does not exist.</summary>
    Task<Result<Quote>?> UpdateAuthorAsync(int id, string author, CancellationToken cancellationToken);
}
