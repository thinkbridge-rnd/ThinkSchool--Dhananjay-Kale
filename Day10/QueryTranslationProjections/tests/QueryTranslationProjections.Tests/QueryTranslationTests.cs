
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QueryTranslationProjections.Data;
using QueryTranslationProjections.DTOs;
using QueryTranslationProjections.Models;

namespace QueryTranslationProjections.Tests;

public sealed class QueryTranslationTests
{
    [Fact]
    public async Task FullEntityQuery_ReturnsAllMappedProperties()
    {
        await using var database = await TestDatabase.CreateAsync();
        var context = database.Context;

        var query = context.Quotes.OrderBy(q => q.Id);

        var sql = query.ToQueryString();
        var quotes = await query.ToListAsync();

        Assert.Equal(5, quotes.Count);
        Assert.All(quotes, quote =>
        {
            Assert.True(quote.Id > 0);
            Assert.False(string.IsNullOrWhiteSpace(quote.Author));
            Assert.False(string.IsNullOrWhiteSpace(quote.Text));
            Assert.NotEqual(default, quote.CreatedAt);
        });

        var selectClause = sql[..sql.IndexOf(
            "FROM", StringComparison.OrdinalIgnoreCase)];

        Assert.Contains("\"q\".\"Id\"", selectClause);
        Assert.Contains("\"q\".\"Author\"", selectClause);
        Assert.Contains("\"q\".\"Text\"", selectClause);
        Assert.Contains("\"q\".\"CreatedAt\"", selectClause);
    }

    [Fact]
    public async Task ProjectionQuery_SelectsOnlyRequestedColumns()
    {
        await using var database = await TestDatabase.CreateAsync();
        var context = database.Context;

        var query = context.Quotes
            .OrderBy(q => q.Id)
            .Select(q => new QuoteSummaryDto
            {
                Author = q.Author,
                CreatedAt = q.CreatedAt
            });

        var sql = query.ToQueryString();
        var quotes = await query.ToListAsync();

        Assert.Equal(5, quotes.Count);
        Assert.All(quotes, quote =>
        {
            Assert.False(string.IsNullOrWhiteSpace(quote.Author));
            Assert.NotEqual(default, quote.CreatedAt);
        });

        var selectClause = sql[..sql.IndexOf(
            "FROM", StringComparison.OrdinalIgnoreCase)];

        Assert.Contains("\"q\".\"Author\"", selectClause);
        Assert.Contains("\"q\".\"CreatedAt\"", selectClause);
        Assert.DoesNotContain("\"q\".\"Id\"", selectClause);
        Assert.DoesNotContain("\"q\".\"Text\"", selectClause);
    }

    [Fact]
    public async Task AccidentalClientSideFiltering_LoadsAllRowsBeforeFiltering()
    {
        await using var database = await TestDatabase.CreateAsync();
        var context = database.Context;

        var query = context.Quotes.OrderBy(q => q.Id);
        var sql = query.ToQueryString();

        var allQuotes = await query.ToListAsync();

        var filteredQuotes = allQuotes
            .Where(q => IsAuthorStartingWithA(q.Author))
            .ToList();

        Assert.Equal(5, allQuotes.Count);
        Assert.Equal(3, filteredQuotes.Count);
        Assert.DoesNotContain("WHERE", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TranslatableFilter_IsExecutedInDatabase()
    {
        await using var database = await TestDatabase.CreateAsync();
        var context = database.Context;

        var query = context.Quotes
            .Where(q => q.Author.StartsWith("A"))
            .OrderBy(q => q.Id);

        var sql = query.ToQueryString();
        var filteredQuotes = await query.ToListAsync();

        Assert.Equal(3, filteredQuotes.Count);
        Assert.Contains("WHERE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("LIKE", sql, StringComparison.OrdinalIgnoreCase);

        Assert.All(filteredQuotes, quote =>
            Assert.StartsWith("A", quote.Author));
    }

    private static bool IsAuthorStartingWithA(string author)
    {
        return author.StartsWith(
            "A",
            StringComparison.OrdinalIgnoreCase);
    }

    private sealed class TestDatabase : IAsyncDisposable
    {
        public SqliteConnection Connection { get; }

        public AppDbContext Context { get; }

        private TestDatabase(
            SqliteConnection connection,
            AppDbContext context)
        {
            Connection = connection;
            Context = context;
        }

        public static async Task<TestDatabase> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();

            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(connection)
                .Options;

            var context = new AppDbContext(options);

            var database = new TestDatabase(connection, context);

            await context.Database.EnsureCreatedAsync();

            await context.Quotes.AddRangeAsync(
                new Quote
                {
                    Author = "Albert Einstein",
                    Text = "Life is like riding a bicycle.",
                    CreatedAt = new DateTime(
                        2026, 1, 10, 10, 0, 0, DateTimeKind.Utc)
                },
                new Quote
                {
                    Author = "Mahatma Gandhi",
                    Text = "Be the change you wish to see.",
                    CreatedAt = new DateTime(
                        2026, 2, 15, 11, 30, 0, DateTimeKind.Utc)
                },
                new Quote
                {
                    Author = "Albert Einstein",
                    Text = "Imagination is more important than knowledge.",
                    CreatedAt = new DateTime(
                        2026, 3, 20, 9, 15, 0, DateTimeKind.Utc)
                },
                new Quote
                {
                    Author = "Steve Jobs",
                    Text = "Stay hungry, stay foolish.",
                    CreatedAt = new DateTime(
                        2026, 4, 5, 14, 0, 0, DateTimeKind.Utc)
                },
                new Quote
                {
                    Author = "A. P. J. Abdul Kalam",
                    Text = "Dream, dream, dream.",
                    CreatedAt = new DateTime(
                        2026, 5, 12, 8, 45, 0, DateTimeKind.Utc)
                });

            await context.SaveChangesAsync();

            return database;
        }

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await Connection.DisposeAsync();
        }
    }
}
