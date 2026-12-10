using System.ComponentModel.DataAnnotations;
using FluentAssertions;
using QuotesApi.Auth;

namespace Quotes.Tests.Unit;

public class JwtOptionsTests
{
    [Fact]
    public void Validate_KeyShorterThan256Bits_ReturnsValidationError()
    {
        // Arrange
        var options = new JwtOptions
        {
            Issuer = "test-issuer",
            Audience = "test-audience",
            Key = "short-key"
        };

        // Act
        var results = options.Validate(
            new ValidationContext(options)).ToList();

        // Assert
        results.Should().ContainSingle();
        results[0].MemberNames.Should().Contain(nameof(JwtOptions.Key));
        results[0].ErrorMessage.Should()
            .Contain("at least 32 bytes");
    }

    [Fact]
    public void Validate_KeyAtLeast256Bits_ReturnsNoValidationError()
    {
        // Arrange
        var options = new JwtOptions
        {
            Issuer = "test-issuer",
            Audience = "test-audience",
            Key = new string('K', JwtOptions.MinimumKeyBytes)
        };

        // Act
        var results = options.Validate(
            new ValidationContext(options)).ToList();

        // Assert
        results.Should().BeEmpty();
    }
}
