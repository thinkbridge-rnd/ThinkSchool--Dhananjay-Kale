using QuotesApi.Models;

namespace QuotesApi.Repositories;

public interface IQuoteRepository
{
    Task<(IReadOnlyList<Quote> Items, int TotalCount)> GetPageAsync(
        int page, int size, CancellationToken cancellationToken);

    Task<Quote?> GetByIdAsync(int id, CancellationToken cancellationToken);
    Task<Quote> CreateAsync(Quote quote, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken);

    /// <summary>Changes the author of a quote. Returns null when the quote does not exist.</summary>
    Task<Result<Quote>?> UpdateAuthorAsync(int id, string author, CancellationToken cancellationToken);
}
