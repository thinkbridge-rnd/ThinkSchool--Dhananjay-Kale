using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

public sealed class QuoteRepository(
    ApplicationDbContext dbContext,
    ILogger<QuoteRepository> logger) : IQuoteRepository
{
    public async Task<(IReadOnlyList<Quote> Items, int TotalCount)> GetPageAsync(
        int page, int size, CancellationToken cancellationToken)
    {
        var query = dbContext.Quotes.AsNoTracking()
            .Where(quote => !quote.IsDeleted)
            .OrderBy(quote => quote.Id);
        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query.Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<Quote?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
        await dbContext.Quotes.AsNoTracking()
            .FirstOrDefaultAsync(
                quote => quote.Id == id && !quote.IsDeleted,
                cancellationToken);

    public async Task<Quote> CreateAsync(Quote quote, CancellationToken cancellationToken)
    {
        dbContext.Quotes.Add(quote);
        await dbContext.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Created quote {QuoteId} by {Author}", quote.Id, quote.Author);
        return quote;
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        var quote = await dbContext.Quotes.FirstOrDefaultAsync(
            item => item.Id == id && !item.IsDeleted,
            cancellationToken);
        if (quote is null)
        {
            return false;
        }

        quote.Delete();
        await dbContext.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Deleted quote {QuoteId}", id);
        return true;
    }

    public async Task<bool> UpdateAuthorByIdAsync(
        int id,
        string author,
        CancellationToken cancellationToken)
    {
        var oldQuote = await dbContext.Quotes.FirstOrDefaultAsync(
            item => item.Id == id && !item.IsDeleted,
            cancellationToken);

        if (oldQuote is null)
        {
            return false;
        }

        oldQuote.UpdateAuthor(author);

        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Updated quote {QuoteId}", id);

        return true;
    }
}