
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Models;

namespace QuotesApi.Auth;

/// <summary>
/// One access/refresh token pair.
/// <see cref="RefreshToken"/> is the raw value: it goes only to the client and is never stored.
/// <see cref="RefreshTokenHash"/> is what the server persists in RefreshTokens.Token.
/// </summary>
public sealed record IssuedTokens(
    string AccessToken,
    string RefreshToken,
    string RefreshTokenHash,
    Guid FamilyId,
    int ExpiresInSeconds);

public sealed class TokenService(IOptions<JwtOptions> options)
{
    private readonly JwtOptions _options = options.Value;
    private readonly JsonWebTokenHandler _handler = new();

    /// <summary>
    /// Refresh tokens live for 7 days. The endpoints set RefreshToken.ExpiresAt
    /// to issue time + this value, at login and at every rotation.
    /// </summary>
    public static readonly TimeSpan RefreshTokenLifetime =
        TimeSpan.FromDays(7);

    /// <summary>
    /// Issues a new token pair for <paramref name="user"/>.
    /// Pass <paramref name="familyId"/> when rotating, so the replacement stays in the
    /// same family as the login that started it; leave it null at login to start a
    /// new family. Reuse detection revokes a whole family at once.
    /// </summary>
    public IssuedTokens Issue(User user, Guid? familyId = null)
    {
        // JWT iat/nbf/exp use system time on purpose. The bearer handler validates
        // lifetime against system time, so issuing from IClock would give tokens
        // that are invalid on arrival whenever the two clocks differ. Refresh-token
        // times are server-side only and come from IClock in the endpoints.
        var now = DateTime.UtcNow;

        // Jwt:AccessTokenMinutes is 15 by default and in appsettings.json. The
        // bearer handler validates lifetime with ClockSkew = 0 (AuthenticationExtensions),
        // so the access token is rejected exactly 15 minutes after it was issued.
        var lifetime = TimeSpan.FromMinutes(_options.AccessTokenMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim("scope", "quotes.write"),
                new Claim("scope", "collections.write")
            ]),
            IssuedAt = now,
            NotBefore = now,
            Expires = now.Add(lifetime),
            SigningCredentials = new SigningCredentials(
                CreateSigningKey(_options.Key),
                SecurityAlgorithms.HmacSha256)
        };

        var refreshToken = CreateRefreshToken();

        return new IssuedTokens(
            _handler.CreateToken(descriptor),
            refreshToken,
            HashRefreshToken(refreshToken),
            familyId ?? Guid.NewGuid(),
            (int)lifetime.TotalSeconds);
    }

    /// <summary>
    /// Hashes a raw refresh token with SHA-256 (uppercase hex, 64 characters).
    /// Only this hash is stored, so a leaked RefreshTokens table cannot be replayed.
    /// A fast unsalted hash is enough here: the input is 512 bits of CSPRNG output,
    /// not a guessable password, so brute force and rainbow tables do not apply.
    /// It is deterministic, which lets the endpoints look a token up by its hash.
    /// </summary>
    public static string HashRefreshToken(string token)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(hash);
    }

    public static SymmetricSecurityKey CreateSigningKey(string key) =>
        new(Encoding.UTF8.GetBytes(key));

    // 64 random bytes (512 bits) from the OS CSPRNG, Base64Url-encoded for transport.
    private static string CreateRefreshToken() =>
        Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));
}
