using EFCoreChangeTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace EFCoreChangeTracker.Demonstrations;

public static class IdentityResolutionDemo
{
    public static async Task RunAsync(
        AppDbContext context,
        CancellationToken cancellationToken = default)
    {
        Console.WriteLine("\n=== Identity Resolution Demo ===");

        var firstQuery = await context.Quotes
            .Where(q => q.Id == 1)
            .FirstAsync(cancellationToken);

        var secondQuery = await context.Quotes
            .Where(q => q.Id == 1)
            .FirstAsync(cancellationToken);

        Console.WriteLine(
            $"Tracking query returns same instance: {ReferenceEquals(firstQuery, secondQuery)}");

        Console.WriteLine(
            $"Tracked Quote entries: {context.ChangeTracker.Entries<EFCoreChangeTracker.Models.Quote>().Count()}");

        var firstNoTrackingQuery = await context.Quotes
            .AsNoTracking()
            .FirstAsync(q => q.Id == 2, cancellationToken);

        var secondNoTrackingQuery = await context.Quotes
            .AsNoTracking()
            .FirstAsync(q => q.Id == 2, cancellationToken);

        Console.WriteLine(
            $"No-tracking query returns same instance: {ReferenceEquals(firstNoTrackingQuery, secondNoTrackingQuery)}");
    }
}