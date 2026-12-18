
using Microsoft.EntityFrameworkCore;
using QueryTranslationProjections.Data;
using QueryTranslationProjections.DTOs;

namespace QueryTranslationProjections.Demonstrations;

public static class ProjectionDemo
{
    public static async Task RunAsync(AppDbContext context)
    {
        Console.WriteLine("\n========== DTO PROJECTION ==========");

        var quotes = await context.Quotes
            .OrderBy(q => q.Id)
            .Select(q => new QuoteSummaryDto
            {
                Author = q.Author,
                CreatedAt = q.CreatedAt
            })
            .ToListAsync();

        foreach (var quote in quotes)
        {
            Console.WriteLine(
                $"Author: {quote.Author}, CreatedAt: {quote.CreatedAt:O}");
        }
    }
}
