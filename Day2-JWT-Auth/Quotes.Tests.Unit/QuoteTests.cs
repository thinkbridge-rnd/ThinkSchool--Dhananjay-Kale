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
        var author = "";
        var text = "";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Author");
    }

    // Every validation branch, with the exact message the API returns.
    // Note "\u0001" alone (above) fails the letter/digit rule first, so the
    // control-character branch needs a value that also contains a letter.
    [Theory]
    [InlineData(null, "Author must be between 1 and 200 characters.")]
    [InlineData(" \t\n ", "Author must be between 1 and 200 characters.")]
    [InlineData("...", "Author must contain at least one letter or digit.")]
    [InlineData("\u200B", "Author must contain at least one letter or digit.")]   // zero-width space
    [InlineData("\U0001F600", "Author must contain at least one letter or digit.")] // emoji only
    [InlineData("John\u0001", "Author must not contain control characters.")]
    [InlineData("Jo\u007Fhn", "Author must not contain control characters.")]     // DEL
    public void Create_InvalidAuthor_ReturnsExpectedMessage(string? author, string expectedMessage)
    {
        // Arrange
        var text = "Valid quote";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(new DomainError("Author", expectedMessage));
    }

    [Theory]
    [InlineData(null, "Text must be between 1 and 1000 characters.")]
    [InlineData("\r\n\t", "Text must be between 1 and 1000 characters.")]
    [InlineData("?!", "Text must contain at least one letter or digit.")]
    [InlineData("Hello\u0007world", "Text must not contain control characters.")] // bell
    [InlineData("Hello\0world", "Text must not contain control characters.")]     // NUL
    public void Create_InvalidText_ReturnsExpectedMessage(string? text, string expectedMessage)
    {
        // Arrange
        var author = "John";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(new DomainError("Text", expectedMessage));
    }

    [Theory]
    [InlineData(Quote.MaxAuthorLength - 1, true)]
    [InlineData(Quote.MaxAuthorLength, true)]
    [InlineData(Quote.MaxAuthorLength + 1, false)]
    public void Create_AuthorLengthAroundMaximum_AcceptsUpToMaximum(int length, bool expectedSuccess)
    {
        // Arrange
        var author = new string('A', length);

        // Act
        var result = Quote.Create(author, "Valid quote");

        // Assert
        result.IsSuccess.Should().Be(expectedSuccess);
    }

    [Theory]
    [InlineData(Quote.MaxTextLength - 1, true)]
    [InlineData(Quote.MaxTextLength, true)]
    [InlineData(Quote.MaxTextLength + 1, false)]
    public void Create_TextLengthAroundMaximum_AcceptsUpToMaximum(int length, bool expectedSuccess)
    {
        // Arrange
        var text = new string('T', length);

        // Act
        var result = Quote.Create("John", text);

        // Assert
        result.IsSuccess.Should().Be(expectedSuccess);
    }

    [Fact]
    public void Create_MaximumLengthValuesWithSurroundingWhitespace_MeasuresLengthAfterNormalization()
    {
        // Arrange
        var author = "   " + new string('A', Quote.MaxAuthorLength) + "   ";
        var text = "\n " + new string('T', Quote.MaxTextLength) + " \n";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Author.Should().HaveLength(Quote.MaxAuthorLength);
        result.Value.Text.Should().HaveLength(Quote.MaxTextLength);
    }

    [Fact]
    public void Create_AuthorWithLetterOutsideBasicMultilingualPlane_ReturnsSuccess()
    {
        // Arrange: U+1D504 MATHEMATICAL FRAKTUR CAPITAL A is a letter encoded as a surrogate pair.
        var author = "\U0001D504";

        // Act
        var result = Quote.Create(author, "Valid quote");

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Author.Should().Be(author);
    }

    [Fact]
    public void Create_AuthorContainsTabsAndLineBreaks_CollapsesThemToSingleSpaces()
    {
        // Arrange
        var author = "John\t\r\nSmith";

        // Act
        var result = Quote.Create(author, "Valid quote");

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Author.Should().Be("John Smith");
    }

    [Fact]
    public void Create_TextContainsCarriageReturnLineFeed_KeepsLineBreaks()
    {
        // Arrange
        var text = "First line\r\nSecond line";

        // Act
        var result = Quote.Create("John", text);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Text.Should().Be(text);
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
