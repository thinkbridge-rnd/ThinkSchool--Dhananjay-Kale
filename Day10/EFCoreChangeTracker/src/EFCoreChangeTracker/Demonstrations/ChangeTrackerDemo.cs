using EFCoreChangeTracker.Data;
using EFCoreChangeTracker.Models;
using Microsoft.EntityFrameworkCore;

namespace EFCoreChangeTracker.Demonstrations;

public static class ChangeTrackerDemo
{
    public static async Task RunAsync(
        AppDbContext context,
        CancellationToken cancellationToken = default)
    {
        Console.WriteLine("\n=== Change Tracker States Demo ===");

        // 1. Added
        var newQuote = new Quote
        {
            Author = "Day10 Demo",
            Text = "Demonstrating EF Core change tracking.",
            CreatedAt = DateTime.UtcNow
        };

        context.Quotes.Add(newQuote);
        PrintState(context, newQuote, "After Add");

        // 2. Unchanged
        await context.SaveChangesAsync(cancellationToken);
        PrintState(context, newQuote, "After SaveChanges");

        // 3. Modified
        newQuote.Text = "Updated quote text.";

        context.ChangeTracker.DetectChanges();
        PrintState(context, newQuote, "After modification");

        // 4. Deleted
        context.Quotes.Remove(newQuote);
        PrintState(context, newQuote, "After Remove");

        // 5. Detached
        context.Entry(newQuote).State = EntityState.Detached;
        PrintState(context, newQuote, "After Detach");

       // Clean up the demonstration record from the database.
       context.Quotes.Remove(newQuote);
       await context.SaveChangesAsync(cancellationToken);
    }

    private static void PrintState(
        AppDbContext context,
        Quote quote,
        string operation)
    {
        Console.WriteLine(
            $"{operation}: {context.Entry(quote).State}");
    }
}