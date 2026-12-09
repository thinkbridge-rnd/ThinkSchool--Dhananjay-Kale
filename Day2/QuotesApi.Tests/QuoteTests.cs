using QuotesApi.Models;

namespace QuotesApi.Tests;

public class QuoteTests
{
    [Fact]
    public void Create_WithValidDetails_ReturnsQuote()
    {
        var result = Quote.Create("Ada Lovelace", "A thoughtful quote.");

        var success = Assert.IsType<QuoteCreationResult.Success>(result);
        Assert.Equal("Ada Lovelace", success.Quote.Author);
        Assert.Equal("A thoughtful quote.", success.Quote.Text);
        Assert.False(success.Quote.IsDeleted);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithInvalidAuthor_ReturnsDomainError(string? author)
    {
        var result = Quote.Create(author, "A thoughtful quote.");

        var failure = Assert.IsType<QuoteCreationResult.Failure>(result);
        Assert.Equal("author", failure.Error.Field);
    }

    [Fact]
    public void Create_WithAuthorLongerThan200Characters_ReturnsDomainError()
    {
        var result = Quote.Create(new string('a', 201), "A thoughtful quote.");

        Assert.IsType<QuoteCreationResult.Failure>(result);
    }

    [Fact]
    public void Create_With200CharacterAuthor_Succeeds()
    {
        var result = Quote.Create(new string('a', 200), "A thoughtful quote.");

        Assert.IsType<QuoteCreationResult.Success>(result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithInvalidText_ReturnsDomainError(string? text)
    {
        var result = Quote.Create("Ada Lovelace", text);

        var failure = Assert.IsType<QuoteCreationResult.Failure>(result);
        Assert.Equal("text", failure.Error.Field);
    }

    [Fact]
    public void Create_WithTextLongerThan1000Characters_ReturnsDomainError()
    {
        var result = Quote.Create("Ada Lovelace", new string('a', 1001));

        Assert.IsType<QuoteCreationResult.Failure>(result);
    }

    [Fact]
    public void Create_With1000CharacterText_Succeeds()
    {
        var result = Quote.Create("Ada Lovelace", new string('a', 1000));

        Assert.IsType<QuoteCreationResult.Success>(result);
    }

    [Fact]
    public void UpdateAuthor_DoesNotChangeText_AndTextHasNoPublicSetter()
    {
        var result = Quote.Create("Ada Lovelace", "Original text.");
        var quote = Assert.IsType<QuoteCreationResult.Success>(result).Quote;

        quote.UpdateAuthor("Grace Hopper");

        Assert.Equal("Grace Hopper", quote.Author);
        Assert.Equal("Original text.", quote.Text);
        Assert.Null(typeof(Quote).GetProperty(nameof(Quote.Text))!.GetSetMethod());
    }

    [Fact]
    public void Delete_SetsIsDeleted()
    {
        var result = Quote.Create("Ada Lovelace", "A thoughtful quote.");
        var quote = Assert.IsType<QuoteCreationResult.Success>(result).Quote;

        quote.Delete();

        Assert.True(quote.IsDeleted);
    }
}
