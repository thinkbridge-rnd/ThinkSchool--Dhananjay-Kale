
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Domain;
using QuotesApi.Features.Authors.Commands;
using QuotesApi.Features.Authors.Queries;
using QuotesApi.Features.Quotes.Commands;
using QuotesApi.Features.Quotes.Queries;

namespace QuotesApi.Tests;

public class CqrsHandlersTests
{
    private static ApplicationDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task CreateAuthor_WithValidName_SavesAuthor()
    {
        using var dbContext = CreateDbContext();
        var handler = new CreateAuthorHandler(dbContext);

        var authorId = await handler.Handle(
            new CreateAuthorCommand("  Robert C. Martin  "),
            CancellationToken.None);

        var author = await dbContext.Authors.FindAsync(authorId);

        Assert.NotNull(author);
        Assert.Equal("Robert C. Martin", author.Name);
    }

    [Fact]
    public async Task CreateAuthor_WithEmptyName_ThrowsArgumentException()
    {
        using var dbContext = CreateDbContext();
        var handler = new CreateAuthorHandler(dbContext);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            handler.Handle(
                new CreateAuthorCommand(" "),
                CancellationToken.None));
    }

    [Fact]
    public async Task CreateQuote_WithValidData_SavesQuote()
    {
        using var dbContext = CreateDbContext();

        var author = new Author { Name = "Robert C. Martin" };
        dbContext.Authors.Add(author);
        await dbContext.SaveChangesAsync();

        var handler = new CreateQuoteHandler(dbContext);

        var quoteId = await handler.Handle(
            new CreateQuoteCommand(
                "Clean code matters.",
                author.Id),
            CancellationToken.None);

        var quote = await dbContext.Quotes.FindAsync(quoteId);

        Assert.NotNull(quote);
        Assert.Equal("Clean code matters.", quote.Text);
        Assert.Equal(author.Id, quote.AuthorId);
        Assert.Equal(DateTimeKind.Utc, quote.CreatedAtUtc.Kind);
    }

    [Fact]
    public async Task CreateQuote_WithInvalidAuthorId_ThrowsArgumentException()
    {
        using var dbContext = CreateDbContext();
        var handler = new CreateQuoteHandler(dbContext);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            handler.Handle(
                new CreateQuoteCommand("A quote.", 999),
                CancellationToken.None));
    }

    [Fact]
    public async Task GetQuoteById_WithExistingQuote_ReturnsQuoteDetails()
    {
        using var dbContext = CreateDbContext();

        var author = new Author { Name = "Robert C. Martin" };
        dbContext.Authors.Add(author);
        await dbContext.SaveChangesAsync();

        var quote = new Quote
        {
            Text = "Clean code matters.",
            AuthorId = author.Id,
            CreatedAtUtc = DateTime.UtcNow
        };

        dbContext.Quotes.Add(quote);
        await dbContext.SaveChangesAsync();

        var handler = new GetQuoteByIdHandler(dbContext);

        var result = await handler.Handle(
            new GetQuoteByIdQuery(quote.Id),
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(quote.Id, result.Id);
        Assert.Equal(quote.Text, result.Text);
        Assert.Equal(author.Name, result.AuthorName);
    }

    [Fact]
    public async Task GetQuoteById_WithMissingId_ReturnsNull()
    {
        using var dbContext = CreateDbContext();
        var handler = new GetQuoteByIdHandler(dbContext);

        var result = await handler.Handle(
            new GetQuoteByIdQuery(999),
            CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetAuthorSummary_ReturnsQuoteCountAndMostRecentQuote()
    {
        using var dbContext = CreateDbContext();

        var author = new Author { Name = "Robert C. Martin" };
        dbContext.Authors.Add(author);
        await dbContext.SaveChangesAsync();

        var olderDate = DateTime.UtcNow.AddDays(-2);
        var newerDate = DateTime.UtcNow.AddDays(-1);

        dbContext.Quotes.AddRange(
            new Quote
            {
                Text = "Older quote.",
                AuthorId = author.Id,
                CreatedAtUtc = olderDate
            },
            new Quote
            {
                Text = "Most recent quote.",
                AuthorId = author.Id,
                CreatedAtUtc = newerDate
            });

        await dbContext.SaveChangesAsync();

        var handler = new GetAuthorSummaryHandler(dbContext);

        var result = await handler.Handle(
            new GetAuthorSummaryQuery(author.Id),
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(2, result.QuoteCount);
        Assert.Equal("Most recent quote.", result.MostRecentQuote);
        Assert.Equal(newerDate, result.MostRecentQuoteCreatedAtUtc);
    }

    [Fact]
    public async Task GetAuthorSummary_WithNoQuotes_ReturnsZeroCount()
    {
        using var dbContext = CreateDbContext();

        var author = new Author { Name = "New Author" };
        dbContext.Authors.Add(author);
        await dbContext.SaveChangesAsync();

        var handler = new GetAuthorSummaryHandler(dbContext);

        var result = await handler.Handle(
            new GetAuthorSummaryQuery(author.Id),
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(0, result.QuoteCount);
        Assert.Null(result.MostRecentQuote);
        Assert.Null(result.MostRecentQuoteCreatedAtUtc);
    }
}
