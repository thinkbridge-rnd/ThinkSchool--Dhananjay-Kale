using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Models;

namespace QuotesApi.Auth;

public sealed record IssuedTokens(string AccessToken, string RefreshToken, int ExpiresInSeconds);

public sealed class TokenService(IOptions<JwtOptions> options)
{
    private readonly JwtOptions _options = options.Value;
    private readonly JsonWebTokenHandler _handler = new();

    public IssuedTokens Issue(User user)
    {
        // Real UTC time, not IClock: JwtBearer validates expiry against the real clock.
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
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            ]),
            IssuedAt = now,
            NotBefore = now,
            Expires = now.Add(lifetime),
            SigningCredentials = new SigningCredentials(
                CreateSigningKey(_options.Key), SecurityAlgorithms.HmacSha256)
        };

        return new IssuedTokens(
            _handler.CreateToken(descriptor),
            CreateRefreshToken(),
            (int)lifetime.TotalSeconds);
    }

    public static SymmetricSecurityKey CreateSigningKey(string key) =>
        new(Encoding.UTF8.GetBytes(key));

    // A cryptographically random value. It is NOT stored and there is no refresh endpoint,
    // so it cannot be redeemed yet.
    private static string CreateRefreshToken() =>
        Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));
}
