using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Domain;

namespace QuotesApi.Features.Quotes.Commands;

public record CreateQuoteCommand(
    string Text,
    int AuthorId);

public class CreateQuoteHandler
{
    private readonly ApplicationDbContext _dbContext;

    public CreateQuoteHandler(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<int> Handle(
        CreateQuoteCommand command,
        CancellationToken cancellationToken)
    {
        var text = command.Text?.Trim();

        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("Quote text is required.");
        }

        if (text.Length > 1000)
        {
            throw new ArgumentException(
                "Quote text cannot exceed 1000 characters.");
        }

        var authorExists = await _dbContext.Authors
            .AnyAsync(
                author => author.Id == command.AuthorId,
                cancellationToken);

        if (!authorExists)
        {
            throw new ArgumentException("Author does not exist.");
        }

        var quote = new Quote
        {
            Text = text,
            AuthorId = command.AuthorId,
            CreatedAtUtc = DateTime.UtcNow
        };

        _dbContext.Quotes.Add(quote);

        await _dbContext.SaveChangesAsync(cancellationToken);

        return quote.Id;
    }
}