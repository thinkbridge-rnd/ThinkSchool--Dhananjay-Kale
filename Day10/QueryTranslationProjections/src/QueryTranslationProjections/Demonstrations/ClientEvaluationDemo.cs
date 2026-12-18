
using Microsoft.EntityFrameworkCore;
using QueryTranslationProjections.Data;

namespace QueryTranslationProjections.Demonstrations;

public static class ClientEvaluationDemo
{
    public static async Task RunAsync(AppDbContext context)
    {
        Console.WriteLine("\n========== CLIENT-SIDE EVALUATION ==========");

        Console.WriteLine("\n--- BEFORE: Accidental client-side filtering ---");

        // AsEnumerable() switches subsequent filtering to LINQ-to-Objects.
        var allQuotes = await context.Quotes
            .OrderBy(q => q.Id)
            .ToListAsync();

        var clientFilteredQuotes = allQuotes
            .Where(q => IsAuthorStartingWithA(q.Author))
            .ToList();

        Console.WriteLine(
            $"Records loaded from database: {allQuotes.Count}");

        Console.WriteLine(
            $"Records remaining after in-memory filtering: {clientFilteredQuotes.Count}");

        Console.WriteLine("\n--- AFTER: Filtering translated to SQL ---");

        var databaseFilteredQuotes = await context.Quotes
            .Where(q => q.Author.StartsWith("A"))
            .OrderBy(q => q.Id)
            .ToListAsync();

        Console.WriteLine(
            $"Records returned by database: {databaseFilteredQuotes.Count}");

        foreach (var quote in databaseFilteredQuotes)
        {
            Console.WriteLine($"Author: {quote.Author}");
        }
    }

    private static bool IsAuthorStartingWithA(string author)
    {
        return author.StartsWith("A", StringComparison.OrdinalIgnoreCase);
    }
}
