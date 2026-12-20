using FluentAssertions;
using QuotesApi.Models;

namespace Quotes.Tests.Unit;

public class RefreshTokenTests
{
    // A fixed instant keeps every test deterministic (no DateTime.UtcNow).
    private static readonly DateTime Now = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void IsExpired_TokenExpiresInFuture_ReturnsFalse()
    {
        // Arrange
        var token = new RefreshToken("token", 1, Guid.NewGuid(), Now.AddDays(1));

        // Act
        var result = token.IsExpired(Now);

        // Assert
        result.Should().BeFalse();
    }

    [Fact]
    public void IsExpired_TokenExpiredInPast_ReturnsTrue()
    {
        // Arrange
        var token = new RefreshToken("token", 1, Guid.NewGuid(), Now.AddMinutes(-1));

        // Act
        var result = token.IsExpired(Now);

        // Assert
        result.Should().BeTrue();
    }

    [Fact]
    public void IsExpired_TokenExpiresExactlyNow_ReturnsTrue()
    {
        // Arrange
        var token = new RefreshToken("token", 1, Guid.NewGuid(), Now);

        // Act
        var result = token.IsExpired(Now);

        // Assert
        result.Should().BeTrue();
    }

    [Fact]
    public void IsRevoked_NewToken_ReturnsFalse()
    {
        // Arrange
        var token = new RefreshToken("token", 1, Guid.NewGuid(), Now.AddDays(1));

        // Act
        var result = token.IsRevoked;

        // Assert
        result.Should().BeFalse();
    }

    [Fact]
    public void Revoke_ActiveToken_SetsRevokedAt()
    {
        // Arrange
        var token = new RefreshToken("token", 1, Guid.NewGuid(), Now.AddDays(1));

        // Act
        token.Revoke(Now);

        // Assert
        token.IsRevoked.Should().BeTrue();
        token.RevokedAt.Should().Be(Now);
    }

    [Fact]
    public void Revoke_WithReplacementToken_StoresReplacement()
    {
        // Arrange
        var token = new RefreshToken("old-token", 1, Guid.NewGuid(), Now.AddDays(1));

        // Act
        token.Revoke(Now, "new-token");

        // Assert
        token.ReplacedByToken.Should().Be("new-token");
    }

    [Fact]
    public void Revoke_AlreadyRevokedToken_PreservesOriginalRevocation()
    {
        // Arrange
        var firstRevocation = Now;
        var secondRevocation = Now.AddMinutes(5);
        var token = new RefreshToken("old-token", 1, Guid.NewGuid(), Now.AddDays(1));
        token.Revoke(firstRevocation, "replacement-1");

        // Act
        token.Revoke(secondRevocation, "replacement-2");

        // Assert
        token.RevokedAt.Should().Be(firstRevocation);
        token.ReplacedByToken.Should().Be("replacement-1");
    }

    [Fact]
    public void WasRotated_RevokedWithReplacement_ReturnsTrue()
    {
        // Arrange
        var token = new RefreshToken("old-token", 1, Guid.NewGuid(), Now.AddDays(1));
        token.Revoke(Now, "new-token");

        // Act
        var result = token.WasRotated;

        // Assert
        result.Should().BeTrue();
    }

    [Fact]
    public void WasRotated_ActiveToken_ReturnsFalse()
    {
        // Arrange
        var token = new RefreshToken("active-token", 1, Guid.NewGuid(), Now.AddDays(1));

        // Act
        var result = token.WasRotated;

        // Assert
        result.Should().BeFalse();
    }

    [Fact]
    public void WasRotated_RevokedWithoutReplacement_ReturnsFalse()
    {
        // Arrange
        var token = new RefreshToken("old-token", 1, Guid.NewGuid(), Now.AddDays(1));
        token.Revoke(Now);

        // Act
        var result = token.WasRotated;

        // Assert
        result.Should().BeFalse();
    }
}
