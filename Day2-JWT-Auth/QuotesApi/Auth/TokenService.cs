
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Models;

namespace QuotesApi.Auth;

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

    public static readonly TimeSpan RefreshTokenLifetime =
        TimeSpan.FromDays(7);

    public IssuedTokens Issue(User user, Guid? familyId = null)
    {
        var now = DateTime.UtcNow;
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

    public static string HashRefreshToken(string token)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(hash);
    }

    public static SymmetricSecurityKey CreateSigningKey(string key) =>
        new(Encoding.UTF8.GetBytes(key));

    private static string CreateRefreshToken() =>
        Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));
}
