
using Microsoft.EntityFrameworkCore;
using QueryTranslationProjections.Models;

namespace QueryTranslationProjections.Data;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(AppDbContext context)
    {
        await context.Database.EnsureCreatedAsync();

        if (await context.Quotes.AnyAsync())
        {
            return;
        }

        var quotes = new[]
        {
            new Quote
            {
                Author = "Albert Einstein",
                Text = "Life is like riding a bicycle. To keep your balance, you must keep moving.",
                CreatedAt = new DateTime(2026, 1, 10, 10, 0, 0, DateTimeKind.Utc)
            },
            new Quote
            {
                Author = "Mahatma Gandhi",
                Text = "Be the change that you wish to see in the world.",
                CreatedAt = new DateTime(2026, 2, 15, 11, 30, 0, DateTimeKind.Utc)
            },
            new Quote
            {
                Author = "Albert Einstein",
                Text = "Imagination is more important than knowledge.",
                CreatedAt = new DateTime(2026, 3, 20, 9, 15, 0, DateTimeKind.Utc)
            },
            new Quote
            {
                Author = "Steve Jobs",
                Text = "Stay hungry, stay foolish.",
                CreatedAt = new DateTime(2026, 4, 5, 14, 0, 0, DateTimeKind.Utc)
            },
            new Quote
            {
                Author = "A. P. J. Abdul Kalam",
                Text = "Dream, dream, dream. Dreams transform into thoughts and thoughts result in action.",
                CreatedAt = new DateTime(2026, 5, 12, 8, 45, 0, DateTimeKind.Utc)
            }
        };

        await context.Quotes.AddRangeAsync(quotes);
        await context.SaveChangesAsync();
    }
}
