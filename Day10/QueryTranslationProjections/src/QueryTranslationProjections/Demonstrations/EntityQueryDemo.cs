
using Microsoft.EntityFrameworkCore;
using QueryTranslationProjections.Data;

namespace QueryTranslationProjections.Demonstrations;

public static class EntityQueryDemo
{
    public static async Task RunAsync(AppDbContext context)
    {
        Console.WriteLine("\n========== FULL ENTITY QUERY ==========");

        var quotes = await context.Quotes
            .OrderBy(q => q.Id)
            .ToListAsync();

        foreach (var quote in quotes)
        {
            Console.WriteLine(
                $"Id: {quote.Id}, Author: {quote.Author}, " +
                $"Text: {quote.Text}, CreatedAt: {quote.CreatedAt:O}");
        }
    }
}
