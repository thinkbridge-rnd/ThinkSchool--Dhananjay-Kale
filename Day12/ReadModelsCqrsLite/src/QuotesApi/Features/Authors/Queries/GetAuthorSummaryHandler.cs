using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Features.Authors.Models;

namespace QuotesApi.Features.Authors.Queries;

public record GetAuthorSummaryQuery(int Id);

public class GetAuthorSummaryHandler
{
    private readonly ApplicationDbContext _dbContext;

    public GetAuthorSummaryHandler(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<AuthorSummaryDto?> Handle(
        GetAuthorSummaryQuery query,
        CancellationToken cancellationToken)
    {
        return await _dbContext.Authors
            .AsNoTracking()
            .Where(author => author.Id == query.Id)
            .Select(author => new AuthorSummaryDto(
                author.Id,
                author.Name,
                author.Quotes.Count(),
                author.Quotes
                    .OrderByDescending(quote => quote.CreatedAtUtc)
                    .ThenByDescending(quote => quote.Id)
                    .Select(quote => quote.Text)
                    .FirstOrDefault(),
                author.Quotes
                    .OrderByDescending(quote => quote.CreatedAtUtc)
                    .ThenByDescending(quote => quote.Id)
                    .Select(quote => (DateTime?)quote.CreatedAtUtc)
                    .FirstOrDefault()))
            .FirstOrDefaultAsync(cancellationToken);
    }
}