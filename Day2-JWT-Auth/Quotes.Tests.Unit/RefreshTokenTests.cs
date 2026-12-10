using FluentAssertions;
using QuotesApi.Models;

namespace Quotes.Tests.Unit;

public class RefreshTokenTests
{
    [Fact]
    public void IsExpired_TokenExpiresInFuture_ReturnsFalse()
    {
        // Arrange
        var now = DateTime.UtcNow;
        var token = new RefreshToken("token", 1, Guid.NewGuid(), now.AddDays(1));

        // Act
        var result = token.IsExpired(now);

        // Assert
        result.Should().BeFalse();
    }

    [Fact]
    public void IsExpired_TokenExpiredInPast_ReturnsTrue()
    {
        // Arrange
        var now = DateTime.UtcNow;
        var token = new RefreshToken("token", 1, Guid.NewGuid(), now.AddMinutes(-1));

        // Act
        var result = token.IsExpired(now);

        // Assert
        result.Should().BeTrue();
    }

    [Fact]
    public void IsExpired_TokenExpiresExactlyNow_ReturnsTrue()
    {
        // Arrange
        var now = DateTime.UtcNow;
        var token = new RefreshToken("token", 1, Guid.NewGuid(), now);

        // Act
        var result = token.IsExpired(now);

        // Assert
        result.Should().BeTrue();
    }

    [Fact]
    public void IsRevoked_NewToken_ReturnsFalse()
    {
        // Arrange
        var token = new RefreshToken("token", 1, Guid.NewGuid(), DateTime.UtcNow.AddDays(1));

        // Act
        var result = token.IsRevoked;

        // Assert
        result.Should().BeFalse();
    }

    [Fact]
    public void Revoke_ActiveToken_SetsRevokedAt()
    {
        // Arrange
        var now = DateTime.UtcNow;
        var token = new RefreshToken("token", 1, Guid.NewGuid(), now.AddDays(1));

        // Act
        token.Revoke(now);

        // Assert
        token.IsRevoked.Should().BeTrue();
        token.RevokedAt.Should().Be(now);
    }

    [Fact]
    public void Revoke_WithReplacementToken_StoresReplacement()
    {
        // Arrange
        var now = DateTime.UtcNow;
        var token = new RefreshToken("old-token", 1, Guid.NewGuid(), now.AddDays(1));

        // Act
        token.Revoke(now, "new-token");

        // Assert
        token.ReplacedByToken.Should().Be("new-token");
    }

    [Fact]
    public void Revoke_AlreadyRevokedToken_PreservesOriginalRevocation()
    {
        // Arrange
        var firstRevocation = DateTime.UtcNow;
        var secondRevocation = firstRevocation.AddMinutes(5);
        var token = new RefreshToken("old-token", 1, Guid.NewGuid(), firstRevocation.AddDays(1));

        // Act
        token.Revoke(firstRevocation, "replacement-1");
        token.Revoke(secondRevocation, "replacement-2");

        // Assert
        token.RevokedAt.Should().Be(firstRevocation);
        token.ReplacedByToken.Should().Be("replacement-1");
    }
    [Fact]
    public void WasRotated_RevokedWithReplacement_ReturnsTrue()
    {
        // Arrange
        var token = new RefreshToken(
            "old-token", 1, Guid.NewGuid(), DateTime.UtcNow.AddDays(1));

        token.Revoke(DateTime.UtcNow, "new-token");

        // Act
        var result = token.WasRotated;

        // Assert
        result.Should().BeTrue();
    }

    [Fact]
    public void WasRotated_ActiveToken_ReturnsFalse()
    {
        var token = new RefreshToken(
            "active-token", 1, Guid.NewGuid(), DateTime.UtcNow.AddDays(1));

        token.WasRotated.Should().BeFalse();
    }

    [Fact]
    public void WasRotated_RevokedWithoutReplacement_ReturnsFalse()
    {
        // Arrange
        var token = new RefreshToken(
            "old-token", 1, Guid.NewGuid(), DateTime.UtcNow.AddDays(1));

        token.Revoke(DateTime.UtcNow);

        // Act
        var result = token.WasRotated;

        // Assert
        result.Should().BeFalse();
    }
}
