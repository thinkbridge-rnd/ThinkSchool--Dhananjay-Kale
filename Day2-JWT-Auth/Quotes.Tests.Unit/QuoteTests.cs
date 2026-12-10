using FluentAssertions;
using QuotesApi.Models;

namespace Quotes.Tests.Unit;

public class QuoteTests
{
    [Fact]
    public void Create_ValidInput_ReturnsSuccess()
    {
        // Arrange
        var author = "John";
        var text = "Be yourself.";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Author.Should().Be(author);
        result.Value.Text.Should().Be(text);
    }

    [Fact]
    public void Create_AuthorHasExtraWhitespace_NormalizesAuthor()
    {
        // Arrange
        var author = "  John    Smith  ";
        var text = "Hello";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Author.Should().Be("John Smith");
    }

    [Fact]
    public void Create_TextHasExtraWhitespace_TrimsText()
    {
        // Arrange
        var author = "John";
        var text = "  Hello world.  ";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Text.Should().Be("Hello world.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("...")]
    [InlineData("\u0001")]
    public void Create_InvalidAuthor_ReturnsAuthorError(string? author)
    {
        // Arrange
        var text = "Valid quote";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Author");
    }

    [Fact]
    public void Create_AuthorExceedsMaximumLength_ReturnsFailure()
    {
        // Arrange
        var author = new string('A', Quote.MaxAuthorLength + 1);

        // Act
        var result = Quote.Create(author, "Valid quote");

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Author");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("...")]
    [InlineData("\u0001")]
    public void Create_InvalidText_ReturnsTextError(string? text)
    {
        // Arrange
        var author = "John";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Text");
    }

    [Fact]
    public void Create_TextExceedsMaximumLength_ReturnsFailure()
    {
        // Arrange
        var text = new string('A', Quote.MaxTextLength + 1);

        // Act
        var result = Quote.Create("John", text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Text");
    }

    [Fact]
    public void Create_TextContainsLineBreaks_AllowsLineBreaks()
    {
        // Arrange
        var text = "First line\nSecond line\tThird line";

        // Act
        var result = Quote.Create("John", text);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Text.Should().Be(text);
    }

    [Fact]
    public void Create_BothAuthorAndTextInvalid_ReturnsAuthorErrorFirst()
    {
        // Arrange
        // Act
        var result = Quote.Create("", "");

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Author");
    }

    [Fact]
    public void ChangeAuthor_ValidAuthor_UpdatesAuthor()
    {
        // Arrange
        var quote = Quote.Create("John", "Hello").Value;

        // Act
        var result = quote.ChangeAuthor("David");

        // Assert
        result.IsSuccess.Should().BeTrue();
        quote.Author.Should().Be("David");
    }

    [Fact]
    public void ChangeAuthor_InvalidAuthor_KeepsOriginalAuthor()
    {
        // Arrange
        var quote = Quote.Create("John", "Hello").Value;

        // Act
        var result = quote.ChangeAuthor("");

        // Assert
        result.IsSuccess.Should().BeFalse();
        quote.Author.Should().Be("John");
    }

    [Fact]
    public void Delete_QuoteIsDeleted_SetsIsDeletedTrue()
    {
        // Arrange
        var quote = Quote.Create("John", "Hello").Value;

        // Act
        quote.Delete();

        // Assert
        quote.IsDeleted.Should().BeTrue();
    }
}
