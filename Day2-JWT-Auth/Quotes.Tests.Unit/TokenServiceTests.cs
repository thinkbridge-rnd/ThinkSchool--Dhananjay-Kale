using FluentAssertions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;
using QuotesApi.Models;

namespace Quotes.Tests.Unit;

public class TokenServiceTests
{
    private static TokenService CreateService(int minutes = 15) =>
        new(Options.Create(new JwtOptions
        {
            Issuer = "unit-tests",
            Audience = "unit-tests",
            Key = "unit-test-signing-key-that-is-at-least-256-bits",
            AccessTokenLifetime = TimeSpan.FromMinutes(minutes)
        }));

    private static User CreateUser() => new("unit@example.com", "not-a-real-hash");

    [Fact]
    public void HashRefreshToken_KnownInput_ReturnsSha256UppercaseHex()
    {
        // Arrange: the standard SHA-256 test vector for "abc".
        const string expected = "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD";

        // Act
        var hash = TokenService.HashRefreshToken("abc");

        // Assert
        hash.Should().Be(expected);
    }

    [Fact]
    public void Issue_NewSession_ReturnsHashOfRawRefreshTokenNotRawValue()
    {
        // Arrange
        var service = CreateService();
        var user = CreateUser();

        // Act
        var tokens = service.Issue(user);

        // Assert
        tokens.RefreshTokenHash.Should().Be(TokenService.HashRefreshToken(tokens.RefreshToken));
        tokens.RefreshTokenHash.Should().NotBe(tokens.RefreshToken);
        tokens.RefreshTokenHash.Should().HaveLength(64);
    }

    [Fact]
    public void Issue_CalledTwice_GeneratesUniqueRefreshTokens()
    {
        // Arrange
        var service = CreateService();
        var user = CreateUser();

        // Act
        var first = service.Issue(user);
        var second = service.Issue(user);

        // Assert
        second.RefreshToken.Should().NotBe(first.RefreshToken);
        second.RefreshTokenHash.Should().NotBe(first.RefreshTokenHash);
    }

    [Fact]
    public void Issue_NewSession_RefreshTokenIs64RandomBytesBase64UrlEncoded()
    {
        // Arrange
        var service = CreateService();
        var user = CreateUser();

        // Act
        var tokens = service.Issue(user);

        // Assert: 512 bits of entropy, URL-safe encoding.
        Base64UrlEncoder.DecodeBytes(tokens.RefreshToken).Should().HaveCount(64);
        tokens.RefreshToken.Should().MatchRegex("^[A-Za-z0-9_-]+$");
    }

    [Fact]
    public void Issue_WithoutFamily_StartsNewFamily_AndWithFamily_KeepsIt()
    {
        // Arrange
        var service = CreateService();
        var user = CreateUser();
        var existingFamily = Guid.NewGuid();

        // Act
        var login = service.Issue(user);
        var rotation = service.Issue(user, existingFamily);

        // Assert
        login.FamilyId.Should().NotBe(Guid.Empty);
        rotation.FamilyId.Should().Be(existingFamily);
    }

    [Fact]
    public void Issue_FifteenMinuteOption_AccessTokenLivesExactly15Minutes()
    {
        // Arrange
        var service = CreateService();
        var user = CreateUser();

        // Act
        var tokens = service.Issue(user);
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(tokens.AccessToken);

        // Assert
        tokens.ExpiresInSeconds.Should().Be(900);
        (jwt.ValidTo - jwt.IssuedAt).Should().Be(TimeSpan.FromMinutes(15));
    }

    // 15 minutes is also the default, so only another value proves that the setting is used.
    [Fact]
    public void Issue_SevenMinuteOption_SetsTokenExpiryAndExpiresInSeconds()
    {
        // Arrange
        var service = CreateService(7);

        // Act
        var tokens = service.Issue(CreateUser());
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(tokens.AccessToken);

        // Assert
        tokens.ExpiresInSeconds.Should().Be(420);
        (jwt.ValidTo - jwt.IssuedAt).Should().Be(TimeSpan.FromMinutes(7));
    }

    [Fact]
    public void RefreshTokenLifetime_Default_IsSevenDays()
    {
        // Arrange
        var expected = TimeSpan.FromDays(7);

        // Act
        var lifetime = TokenService.RefreshTokenLifetime;

        // Assert
        lifetime.Should().Be(expected);
    }
}
