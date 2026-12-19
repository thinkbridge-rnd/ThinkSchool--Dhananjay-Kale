using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Features.Quotes.Models;

namespace QuotesApi.Features.Quotes.Queries;

public record GetQuoteByIdQuery(int Id);

public class GetQuoteByIdHandler
{
    private readonly ApplicationDbContext _dbContext;

    public GetQuoteByIdHandler(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<QuoteDetailsDto?> Handle(
        GetQuoteByIdQuery query,
        CancellationToken cancellationToken)
    {
        return await _dbContext.Quotes
            .AsNoTracking()
            .Where(quote => quote.Id == query.Id)
            .Select(quote => new QuoteDetailsDto(
                quote.Id,
                quote.Text,
                quote.AuthorId,
                quote.Author.Name,
                quote.CreatedAtUtc))
            .FirstOrDefaultAsync(cancellationToken);
    }
}