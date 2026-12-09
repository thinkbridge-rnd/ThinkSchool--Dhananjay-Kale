using FluentAssertions;
using QuotesApi.Models;

namespace Tests.Domain;

public class QuoteTests
{
    // Valid creation

    [Fact]
    public void Create_WithValidAuthorAndText_ShouldSucceed()
    {
        var result = Quote.Create("Maya Angelou", "Nothing will work unless you do.");

        result.IsSuccess.Should().BeTrue();
        result.Error.Should().BeNull();
        result.Value.Author.Should().Be("Maya Angelou");
        result.Value.Text.Should().Be("Nothing will work unless you do.");
        result.Value.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public void Create_ShouldTrimAuthorAndText()
    {
        var result = Quote.Create("  Maya Angelou  ", "  Some text.  ");

        result.Value.Author.Should().Be("Maya Angelou");
        result.Value.Text.Should().Be("Some text.");
    }

    [Fact]
    public void Create_WithBoundaryLengths_ShouldSucceed()
    {
        Quote.Create("A", "T").IsSuccess.Should().BeTrue();
        Quote.Create(new string('A', 200), new string('T', 1000)).IsSuccess.Should().BeTrue();
    }

    // Invalid author

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithMissingAuthor_ShouldReturnAuthorError(string? author)
    {
        var result = Quote.Create(author, "Valid text");

        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Author");
    }

    [Fact]
    public void Create_WithAuthorLongerThan200Characters_ShouldReturnAuthorError()
    {
        var result = Quote.Create(new string('A', 201), "Valid text");

        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Author");
        result.Error.Message.Should().Contain("200");
    }

    // Invalid text

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithMissingText_ShouldReturnTextError(string? text)
    {
        var result = Quote.Create("Valid author", text);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Text");
    }

    [Fact]
    public void Create_WithTextLongerThan1000Characters_ShouldReturnTextError()
    {
        var result = Quote.Create("Valid author", new string('T', 1001));

        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Text");
        result.Error.Message.Should().Contain("1000");
    }

    [Fact]
    public void Value_OnFailedResult_ShouldThrow()
    {
        var result = Quote.Create("", "");

        var act = () => result.Value;

        act.Should().Throw<InvalidOperationException>();
    }

    // Meaningful content

    [Theory]
    [InlineData("...")]
    [InlineData("!!! ---")]
    [InlineData("​")]         // zero-width space: not whitespace to .NET, renders as blank
    [InlineData("​​")]
    public void Create_WithAuthorWithoutLetterOrDigit_ShouldReturnAuthorError(string author)
    {
        var result = Quote.Create(author, "Valid text");

        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Author");
        result.Error.Message.Should().Contain("letter or digit");
    }

    [Theory]
    [InlineData("...")]
    [InlineData("?!")]
    [InlineData("​")]
    public void Create_WithTextWithoutLetterOrDigit_ShouldReturnTextError(string text)
    {
        var result = Quote.Create("Valid author", text);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Text");
        result.Error.Message.Should().Contain("letter or digit");
    }

    [Fact]
    public void Create_WithControlCharacterInAuthor_ShouldReturnAuthorError()
    {
        var result = Quote.Create("Maya\0Angelou", "Valid text");

        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Author");
        result.Error.Message.Should().Contain("control characters");
    }

    [Fact]
    public void Create_WithControlCharacterInText_ShouldReturnTextError()
    {
        var result = Quote.Create("Valid author", "Bad\u001Btext");

        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Text");
        result.Error.Message.Should().Contain("control characters");
    }

    [Fact]
    public void Create_WithLineBreaksAndTabsInText_ShouldKeepThem()
    {
        var result = Quote.Create("Robert Frost", "Two roads diverged in a wood,\r\nand I\ttook the one less traveled by.");

        result.IsSuccess.Should().BeTrue();
        result.Value.Text.Should().Be("Two roads diverged in a wood,\r\nand I\ttook the one less traveled by.");
    }

    [Fact]
    public void Create_ShouldCollapseWhitespaceInAuthor()
    {
        var result = Quote.Create("  Maya \t  Angelou\n ", "Valid text");

        result.Value.Author.Should().Be("Maya Angelou");
    }

    [Fact]
    public void ChangeAuthor_ShouldApplySameRulesAsCreate()
    {
        var quote = Quote.Create("Old Author", "Original text").Value;

        quote.ChangeAuthor("...").IsSuccess.Should().BeFalse();
        quote.Author.Should().Be("Old Author");

        quote.ChangeAuthor("New   Author").IsSuccess.Should().BeTrue();
        quote.Author.Should().Be("New Author");
    }

    // These real, short quotes and authors must keep passing: the rules
    // reject only content no real quote could have.
    [Theory]
    [InlineData("老子", "道")]                        // Laozi, 2 characters
    [InlineData("孔子", "仁")]                        // Confucius
    [InlineData("Q", "No.")]
    [InlineData("50 Cent", "Get rich or die tryin'.")]
    [InlineData("Jean-Paul Sartre", "Hell is other people.")]
    [InlineData("John", "Jesus wept.")]
    [InlineData("حافظ", "Even after all this time the sun never says to the earth, \"You owe me.\"")]
    [InlineData("فروغ‌فرخزاد", "Valid text")] // Persian name with a zero-width non-joiner
    [InlineData("Anonymous", "𠀀 is a valid character")] // character outside the BMP
    public void Create_WithShortOrNonLatinRealContent_ShouldSucceed(string author, string text)
    {
        Quote.Create(author, text).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Create_WithTextMadeOfOneCharacterOutsideBmp_ShouldSucceed()
    {
        Quote.Create("Author", "𠀀").IsSuccess.Should().BeTrue();
    }

    // Immutable Text

    [Fact]
    public void Text_ShouldHaveNoSetter()
    {
        var textProperty = typeof(Quote).GetProperty(nameof(Quote.Text))!;

        textProperty.CanWrite.Should().BeFalse();
    }

    [Fact]
    public void ChangeAuthor_WithValidAuthor_ShouldChangeAuthorButNotText()
    {
        var quote = Quote.Create("Old Author", "Original text").Value;

        var result = quote.ChangeAuthor("  New Author  ");

        result.IsSuccess.Should().BeTrue();
        quote.Author.Should().Be("New Author");
        quote.Text.Should().Be("Original text");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ChangeAuthor_WithMissingAuthor_ShouldReturnErrorAndKeepAuthor(string? author)
    {
        var quote = Quote.Create("Old Author", "Original text").Value;

        var result = quote.ChangeAuthor(author);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Field.Should().Be("Author");
        quote.Author.Should().Be("Old Author");
    }

    [Fact]
    public void ChangeAuthor_WithAuthorLongerThan200Characters_ShouldReturnErrorAndKeepAuthor()
    {
        var quote = Quote.Create("Old Author", "Original text").Value;

        var result = quote.ChangeAuthor(new string('A', 201));

        result.IsSuccess.Should().BeFalse();
        quote.Author.Should().Be("Old Author");
    }

    // Soft deletion

    [Fact]
    public void Delete_ShouldMarkQuoteAsDeleted()
    {
        var quote = Quote.Create("Author", "Text").Value;

        quote.Delete();

        quote.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public void Delete_CalledTwice_ShouldRemainDeleted()
    {
        var quote = Quote.Create("Author", "Text").Value;

        quote.Delete();
        quote.Delete();

        quote.IsDeleted.Should().BeTrue();
    }
}
