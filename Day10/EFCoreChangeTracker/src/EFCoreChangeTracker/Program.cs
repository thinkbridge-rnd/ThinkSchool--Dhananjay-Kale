using EFCoreChangeTracker.Data;
using EFCoreChangeTracker.Demonstrations;
using Microsoft.EntityFrameworkCore;

Console.WriteLine("Day 10 - EF Core Change Tracker Demonstration");

var databasePath = Path.Combine(
    AppContext.BaseDirectory,
    "efcore-change-tracker.db");

var options = new DbContextOptionsBuilder<AppDbContext>()
    .UseSqlite($"Data Source={databasePath}")
    .Options;

// Initialize SQLite database and seed 10,000 records.
await using (var initializationContext = new AppDbContext(options))
{
    await DatabaseInitializer.InitializeAsync(initializationContext);

    Console.WriteLine(
        $"Database initialized with {await initializationContext.Quotes.CountAsync()} quotes.");
}

// Run identity resolution demonstration.
await using (var context = new AppDbContext(options))
{
    await IdentityResolutionDemo.RunAsync(context);
}

// Run change tracker states demonstration.
await using (var context = new AppDbContext(options))
{
    await ChangeTrackerDemo.RunAsync(context);
}

// Run tracking vs no-tracking demonstration.
await using (var context = new AppDbContext(options))
{
    await NoTrackingDemo.RunAsync(context);
}

Console.WriteLine("\nAll demonstrations completed.");