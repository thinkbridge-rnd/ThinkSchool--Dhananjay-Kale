using FluentAssertions;
using QuotesApi.Infrastructure;

namespace Quotes.Tests.Unit;

public class CollectionNameFormatterTests
{
    [Fact]
    public void Format_NameWithWhitespace_ReturnsTrimmedName()
    {
        // Arrange
        var formatter = new CollectionNameFormatter();

        // Act
        var result = formatter.Format("  My Collection  ");

        // Assert
        result.Should().Be("My Collection");
    }

    [Fact]
    public void Format_NameWithoutWhitespace_ReturnsSameName()
    {
        // Arrange
        var formatter = new CollectionNameFormatter();

        // Act
        var result = formatter.Format("MyCollection");

        // Assert
        result.Should().Be("MyCollection");
    }

    [Fact]
    public void Format_EmptyName_ReturnsEmptyName()
    {
        // Arrange
        var formatter = new CollectionNameFormatter();

        // Act
        var result = formatter.Format("");

        // Assert
        result.Should().BeEmpty();
    }
}