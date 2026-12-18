using EFCoreChangeTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace EFCoreChangeTracker.Demonstrations;

public static class NoTrackingDemo
{
    public static async Task RunAsync(
        AppDbContext context,
        CancellationToken cancellationToken = default)
    {
        Console.WriteLine("\n=== Tracking vs No-Tracking Read Demo ===");

        // Normal tracking query
        context.ChangeTracker.Clear();

        var trackedQuotes = await context.Quotes
            .OrderBy(q => q.Id)
            .ToListAsync(cancellationToken);

        var trackedCount = context.ChangeTracker
            .Entries()
            .Count();

        Console.WriteLine(
            $"Tracking query records: {trackedQuotes.Count}");

        Console.WriteLine(
            $"Entities tracked: {trackedCount}");

        // No-tracking query
        context.ChangeTracker.Clear();

        var untrackedQuotes = await context.Quotes
            .AsNoTracking()
            .OrderBy(q => q.Id)
            .ToListAsync(cancellationToken);

        var untrackedCount = context.ChangeTracker
            .Entries()
            .Count();

        Console.WriteLine(
            $"AsNoTracking query records: {untrackedQuotes.Count}");

        Console.WriteLine(
            $"Entities tracked: {untrackedCount}");
    }
}