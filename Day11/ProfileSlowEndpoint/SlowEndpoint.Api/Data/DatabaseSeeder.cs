using Microsoft.EntityFrameworkCore;
using SlowEndpoint.Api.Models;

namespace SlowEndpoint.Api.Data;

public static class DatabaseSeeder
{
    public static async Task SeedAsync(
        PerformanceDbContext context,
        CancellationToken cancellationToken = default)
    {
        await context.Database.EnsureCreatedAsync(cancellationToken);

        if (await context.Authors.AnyAsync(cancellationToken))
        {
            return;
        }

        const int authorCount = 100;
        const int quotesPerAuthor = 1000;

        var baseTime = DateTime.UtcNow;

        for (var authorNumber = 1; authorNumber <= authorCount; authorNumber++)
        {
            var author = new Author
            {
                Name = $"Author {authorNumber:D3}"
            };

            context.Authors.Add(author);

            await context.SaveChangesAsync(cancellationToken);

            var quotes = Enumerable
                .Range(1, quotesPerAuthor)
                .Select(quoteNumber => new Quote
                {
                    AuthorId = author.Id,
                    Text = $"Quote {quoteNumber} written by {author.Name}.",
                    CreatedAt = baseTime.AddDays(
                        -((authorNumber * 17 + quoteNumber) % 365))
                })
                .ToList();

            context.Quotes.AddRange(quotes);

            await context.SaveChangesAsync(cancellationToken);
        }
    }
}