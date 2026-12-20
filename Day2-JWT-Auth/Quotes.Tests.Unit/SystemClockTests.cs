using FluentAssertions;
using QuotesApi.Infrastructure;

namespace Quotes.Tests.Unit;

public class SystemClockTests
{
    [Fact]
    public void UtcNow_Called_ReturnsCurrentUtcTime()
    {
        // Arrange
        var clock = new SystemClock();
        var before = DateTimeOffset.UtcNow;

        // Act
        var result = clock.UtcNow;

        // Assert
        var after = DateTimeOffset.UtcNow;
        result.Should().BeOnOrAfter(before);
        result.Should().BeOnOrBefore(after);
        result.Offset.Should().Be(TimeSpan.Zero);
    }
}