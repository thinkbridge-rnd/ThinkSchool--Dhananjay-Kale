using EFCoreChangeTracker.Models;
using Microsoft.EntityFrameworkCore;

namespace EFCoreChangeTracker.Data;

public static class DatabaseInitializer
{
    public const int RecordCount = 10_000;

    public static async Task InitializeAsync(
        AppDbContext context,
        CancellationToken cancellationToken = default)
    {
        await context.Database.EnsureCreatedAsync(cancellationToken);

        if (await context.Quotes.AnyAsync(cancellationToken))
        {
            return;
        }

        var quotes = Enumerable.Range(1, RecordCount)
            .Select(i => new Quote
            {
                Author = $"Author {i % 100}",
                Text = $"Sample quote number {i}",
                CreatedAt = DateTime.UtcNow.AddMinutes(-i)
            });

        await context.Quotes.AddRangeAsync(quotes, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
    }
}