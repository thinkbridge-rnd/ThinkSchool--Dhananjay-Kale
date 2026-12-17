
using EFCoreChangeTracker.Data;
using EFCoreChangeTracker.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace EFCoreChangeTracker.Tests;

public sealed class ChangeTrackerTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;

    public ChangeTrackerTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        using var context = new AppDbContext(_options);

        context.Database.EnsureCreated();

        context.Quotes.AddRange(
            new Quote
            {
                Author = "Author One",
                Text = "First test quote",
                CreatedAt = DateTime.UtcNow
            },
            new Quote
            {
                Author = "Author Two",
                Text = "Second test quote",
                CreatedAt = DateTime.UtcNow
            });

        context.SaveChanges();
    }

    [Fact]
    public async Task TrackingQuery_TracksEntities()
    {
        await using var context = new AppDbContext(_options);

        var quotes = await context.Quotes.ToListAsync();

        Assert.Equal(2, quotes.Count);
        Assert.Equal(2, context.ChangeTracker.Entries<Quote>().Count());
    }

    [Fact]
    public async Task NoTrackingQuery_DoesNotTrackEntities()
    {
        await using var context = new AppDbContext(_options);

        var quotes = await context.Quotes
            .AsNoTracking()
            .ToListAsync();

        Assert.Equal(2, quotes.Count);
        Assert.Empty(context.ChangeTracker.Entries<Quote>());
    }

    [Fact]
    public async Task TrackingQuery_ResolvesSameIdentity()
    {
        await using var context = new AppDbContext(_options);

        var first = await context.Quotes.FirstAsync(q => q.Id == 1);
        var second = await context.Quotes.FirstAsync(q => q.Id == 1);

        Assert.Same(first, second);
    }

    [Fact]
    public async Task NoTrackingQuery_ReturnsSeparateInstances()
    {
        await using var context = new AppDbContext(_options);

        var first = await context.Quotes
            .AsNoTracking()
            .FirstAsync(q => q.Id == 1);

        var second = await context.Quotes
            .AsNoTracking()
            .FirstAsync(q => q.Id == 1);

        Assert.NotSame(first, second);
        Assert.Empty(context.ChangeTracker.Entries<Quote>());
    }

    [Fact]
    public async Task ModifiedEntity_IsDetectedAndSaved()
    {
        await using (var context = new AppDbContext(_options))
        {
            var quote = await context.Quotes.FirstAsync(q => q.Id == 1);

            quote.Text = "Updated test quote";

            context.ChangeTracker.DetectChanges();

            Assert.Equal(
                EntityState.Modified,
                context.Entry(quote).State);

            await context.SaveChangesAsync();

            Assert.Equal(
                EntityState.Unchanged,
                context.Entry(quote).State);
        }

        await using var verificationContext = new AppDbContext(_options);

        var updatedQuote = await verificationContext.Quotes
            .AsNoTracking()
            .FirstAsync(q => q.Id == 1);

        Assert.Equal("Updated test quote", updatedQuote.Text);
    }

    public void Dispose()
    {
        _connection.Dispose();
    }
}
