using FluentAssertions;
using QuotesApi.Models;

namespace Quotes.Tests.Unit;

public class ResultTests
{
    [Fact]
    public void Success_ValidValue_ReturnsSuccessfulResult()
    {
        // Arrange
        var expected = "Hello";

        // Act
        var result = Result<string>.Success(expected);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(expected);
        result.Error.Should().BeNull();
    }

    [Fact]
    public void Failure_ValidError_ReturnsFailedResult()
    {
        // Arrange
        var error = new DomainError("Author", "Invalid author");

        // Act
        var result = Result<string>.Failure(error);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(error);
    }

    [Fact]
    public void Value_FailedResult_ThrowsInvalidOperationException()
    {
        // Arrange
        var result = Result<string>.Failure(
            new DomainError("Text", "Invalid text"));

        // Act
        var action = () => result.Value;

        // Assert
        action.Should().Throw<InvalidOperationException>()
            .WithMessage("A failed result has no value.");
    }
}
