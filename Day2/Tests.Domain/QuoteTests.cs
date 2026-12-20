using System.Reflection;
using FluentAssertions;
using QuotesApi.Models;

namespace Tests.Domain;

public class QuoteTests
{
    private const string ValidAuthor = "Ada Lovelace";
    private const string ValidText = "That brain of mine is something more than merely mortal.";

    // ---- Creation ---------------------------------------------------------

    [Fact]
    public void Create_WithValidInput_ReturnsSuccessWithQuote()
    {
        var result = Quote.Create(ValidAuthor, ValidText);

        var quote = result.Should().BeOfType<QuoteCreationResult.Success>().Subject.Quote;
        quote.Author.Should().Be(ValidAuthor);
        quote.Text.Should().Be(ValidText);
        quote.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public void Quote_HasNoPublicConstructor_SoCreateIsTheOnlyEntryPoint()
    {
        typeof(Quote).GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .Should().BeEmpty();
    }

    // ---- Author invariants ------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   \t\n")]
    public void Create_WithMissingOrWhitespaceAuthor_ReturnsAuthorRequiredError(string? author)
    {
        var result = Quote.Create(author, ValidText);

        var failure = result.Should().BeOfType<QuoteCreationResult.Failure>().Subject;
        failure.Error.Should().Be(new QuoteError("author", "Author is required."));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(200)]
    public void Create_WithAuthorAtLengthBoundary_Succeeds(int length)
    {
        var author = new string('a', length);

        var result = Quote.Create(author, ValidText);

        result.Should().BeOfType<QuoteCreationResult.Success>()
            .Which.Quote.Author.Should().HaveLength(length);
    }

    [Fact]
    public void Create_WithAuthorOf201Characters_ReturnsAuthorLengthError()
    {
        var result = Quote.Create(new string('a', 201), ValidText);

        var failure = result.Should().BeOfType<QuoteCreationResult.Failure>().Subject;
        failure.Error.Should().Be(new QuoteError("author", "Author cannot exceed 200 characters."));
    }

    // ---- Text invariants --------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   \t\n")]
    public void Create_WithMissingOrWhitespaceText_ReturnsTextRequiredError(string? text)
    {
        var result = Quote.Create(ValidAuthor, text);

        var failure = result.Should().BeOfType<QuoteCreationResult.Failure>().Subject;
        failure.Error.Should().Be(new QuoteError("text", "Text is required."));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    public void Create_WithTextAtLengthBoundary_Succeeds(int length)
    {
        var text = new string('a', length);

        var result = Quote.Create(ValidAuthor, text);

        result.Should().BeOfType<QuoteCreationResult.Success>()
            .Which.Quote.Text.Should().HaveLength(length);
    }

    [Fact]
    public void Create_WithTextOf1001Characters_ReturnsTextLengthError()
    {
        var result = Quote.Create(ValidAuthor, new string('a', 1001));

        var failure = result.Should().BeOfType<QuoteCreationResult.Failure>().Subject;
        failure.Error.Should().Be(new QuoteError("text", "Text cannot exceed 1000 characters."));
    }

    [Fact]
    public void Create_WhenInvalid_ProducesNoQuote()
    {
        // Failure carries only the error: there is no Quote instance a caller could persist.
        var result = Quote.Create(" ", " ");

        result.Should().BeOfType<QuoteCreationResult.Failure>();
        result.Should().NotBeOfType<QuoteCreationResult.Success>();
        typeof(QuoteCreationResult.Failure).GetProperties()
            .Should().NotContain(property => property.PropertyType == typeof(Quote));
    }

    // ---- Text immutability ------------------------------------------------

    [Fact]
    public void Text_HasNoPublicOrInternalSetter()
    {
        var setter = typeof(Quote).GetProperty(nameof(Quote.Text))!.SetMethod;

        // EF Core needs a private setter to materialize rows; nothing else may write it.
        setter.Should().NotBeNull();
        setter!.IsPrivate.Should().BeTrue();
    }

    [Fact]
    public void Quote_ExposesNoPublicOperationThatTakesNewText()
    {
        var mutators = typeof(Quote)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName)
            .Select(method => method.Name);

        mutators.Should().BeEquivalentTo(nameof(Quote.UpdateAuthor), nameof(Quote.Delete));
    }

    [Fact]
    public void UpdateAuthor_WithValidAuthor_ChangesAuthorAndLeavesTextUnchanged()
    {
        var quote = CreateValidQuote();

        quote.UpdateAuthor("Grace Hopper");

        quote.Author.Should().Be("Grace Hopper");
        quote.Text.Should().Be(ValidText);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void UpdateAuthor_WithBlankAuthor_ThrowsAndKeepsOriginalAuthor(string? author)
    {
        var quote = CreateValidQuote();

        var act = () => quote.UpdateAuthor(author);

        act.Should().Throw<ArgumentException>().WithMessage("Author is required.*");
        quote.Author.Should().Be(ValidAuthor);
    }

    [Fact]
    public void UpdateAuthor_WithAuthorOf201Characters_ThrowsAndKeepsOriginalAuthor()
    {
        var quote = CreateValidQuote();

        var act = () => quote.UpdateAuthor(new string('a', 201));

        act.Should().Throw<ArgumentException>()
            .WithMessage("Author cannot exceed 200 characters.*");
        quote.Author.Should().Be(ValidAuthor);
    }

    // ---- Soft deletion ----------------------------------------------------

    [Fact]
    public void Delete_SetsIsDeletedAndKeepsData()
    {
        var quote = CreateValidQuote();

        quote.Delete();

        quote.IsDeleted.Should().BeTrue();
        quote.Author.Should().Be(ValidAuthor);
        quote.Text.Should().Be(ValidText);
    }

    [Fact]
    public void Delete_CalledTwice_StaysDeletedWithoutError()
    {
        var quote = CreateValidQuote();
        quote.Delete();

        var act = () => quote.Delete();

        act.Should().NotThrow();
        quote.IsDeleted.Should().BeTrue();
    }

    private static Quote CreateValidQuote() =>
        ((QuoteCreationResult.Success)Quote.Create(ValidAuthor, ValidText)).Quote;
}
