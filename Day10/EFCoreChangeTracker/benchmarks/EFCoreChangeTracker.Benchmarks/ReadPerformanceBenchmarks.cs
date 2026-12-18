
using BenchmarkDotNet.Attributes;
using EFCoreChangeTracker.Data;
using EFCoreChangeTracker.Models;
using Microsoft.EntityFrameworkCore;

namespace EFCoreChangeTracker.Benchmarks;

[MemoryDiagnoser]
public class ReadPerformanceBenchmarks
{
    private DbContextOptions<AppDbContext> _options = null!;

    private string _databasePath = string.Empty;

    [GlobalSetup]
    public void Setup()
    {
        _databasePath = Path.Combine(
            Path.GetTempPath(),
            $"EFCoreChangeTracker-{Guid.NewGuid():N}.db");

        var connectionString =
            $"Data Source={_databasePath};Pooling=False";

        _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connectionString)
            .Options;

        using var context = new AppDbContext(_options);

        context.Database.EnsureCreated();

        var quotes = Enumerable.Range(1, 10_000)
            .Select(i => new Quote
            {
                Author = $"Author {i % 100}",
                Text = $"Benchmark quote number {i}",
                CreatedAt = DateTime.UtcNow.AddMinutes(-i)
            });

        context.Quotes.AddRange(quotes);
        context.SaveChanges();

        Console.WriteLine(
            $"Benchmark database seeded with {context.Quotes.Count()} quotes.");
    }

    [Benchmark(Baseline = true)]
    public async Task<int> TrackingRead()
    {
        await using var context = new AppDbContext(_options);

        var quotes = await context.Quotes.ToListAsync();

        return quotes.Count;
    }

    [Benchmark]
    public async Task<int> NoTrackingRead()
    {
        await using var context = new AppDbContext(_options);

        var quotes = await context.Quotes
            .AsNoTracking()
            .ToListAsync();

        return quotes.Count;
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }
    }
}
