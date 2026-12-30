using System.ComponentModel.DataAnnotations;
using System.Globalization;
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

    // The rule counts UTF-8 bytes, not characters: 'é' is 2 bytes.
    [Theory]
    [InlineData('K', 31, false)]
    [InlineData('K', 32, true)]
    [InlineData('é', 15, false)] // 30 bytes
    [InlineData('é', 16, true)]  // 32 bytes, only 16 characters
    public void Validate_KeyAroundMinimumByteLength_RejectsBelow32Bytes(char keyChar, int count, bool expectedValid)
    {
        // Arrange
        var options = new JwtOptions
        {
            Issuer = "test-issuer",
            Audience = "test-audience",
            Key = new string(keyChar, count)
        };

        // Act
        var results = options.Validate(new ValidationContext(options)).ToList();

        // Assert
        results.Should().HaveCount(expectedValid ? 0 : 1);
    }

    [Theory]
    [InlineData("-00:15:00", false)]
    [InlineData("00:00:59", false)]
    [InlineData("00:01:00", true)]
    [InlineData("1.00:00:00", true)]
    [InlineData("1.00:00:01", false)]
    [InlineData("15", false)] // 15 days, not 15 minutes
    public void TryValidateObject_AccessTokenLifetimeAroundRange_AcceptsOneMinuteToOneDay(string lifetime, bool expectedValid)
    {
        // Arrange
        var options = new JwtOptions
        {
            Issuer = "test-issuer",
            Audience = "test-audience",
            Key = new string('K', JwtOptions.MinimumKeyBytes),
            AccessTokenLifetime = TimeSpan.Parse(lifetime, CultureInfo.InvariantCulture)
        };
        var results = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);

        // Assert
        isValid.Should().Be(expectedValid);
        if (!expectedValid)
            results.Should().ContainSingle().Which.MemberNames.Should().Equal(nameof(JwtOptions.AccessTokenLifetime));
    }

    [Theory]
    [InlineData(nameof(JwtOptions.Issuer))]
    [InlineData(nameof(JwtOptions.Audience))]
    public void TryValidateObject_RequiredSettingEmpty_ReturnsRequiredError(string emptyMember)
    {
        // Arrange
        var options = new JwtOptions
        {
            Issuer = emptyMember == nameof(JwtOptions.Issuer) ? "" : "test-issuer",
            Audience = emptyMember == nameof(JwtOptions.Audience) ? "" : "test-audience",
            Key = new string('K', JwtOptions.MinimumKeyBytes)
        };
        var results = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);

        // Assert
        isValid.Should().BeFalse();
        results.Should().ContainSingle().Which.MemberNames.Should().Equal(emptyMember);
    }

    [Fact]
    public void TryValidateObject_KeyMissing_ReportsRequiredError()
    {
        // Arrange
        var options = new JwtOptions { Issuer = "test-issuer", Audience = "test-audience", Key = "" };
        var results = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);

        // Assert: [Required] fails first; IValidatableObject runs only after attributes pass.
        isValid.Should().BeFalse();
        results.Should().ContainSingle().Which.ErrorMessage.Should().Contain("Key field is required");
    }
}
