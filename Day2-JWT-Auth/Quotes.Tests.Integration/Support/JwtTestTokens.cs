using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;

namespace Quotes.Tests.Integration.Support;

/// <summary>
/// Builds access tokens for cases the real login endpoint cannot produce
/// (expired, wrong key, wrong issuer, missing scope...). Tokens are signed with
/// the issuer, audience and key the running host itself validates against
/// (read from its IOptions&lt;JwtOptions&gt;), so the only thing that differs from
/// a real token is the property under test. Production validation is untouched.
/// </summary>
public static class JwtTestTokens
{
    public static string Create(
        JwtOptions options,
        string subject = "1",
        string[]? scopes = null,
        DateTime? expires = null,
        string? issuer = null,
        string? audience = null,
        string? signingKey = null,
        bool sign = true)
    {
        var expiresAt = expires ?? DateTime.UtcNow.AddMinutes(15);
        var issuedAt = expiresAt.AddMinutes(-15);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, subject),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        claims.AddRange((scopes ?? []).Select(scope => new Claim("scope", scope)));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer ?? options.Issuer,
            Audience = audience ?? options.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = issuedAt,
            NotBefore = issuedAt,
            Expires = expiresAt,
            SigningCredentials = sign
                ? new SigningCredentials(
                    TokenService.CreateSigningKey(signingKey ?? options.Key),
                    SecurityAlgorithms.HmacSha256)
                : null
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>
    /// Takes a real, valid token and rewrites one payload claim while keeping
    /// the original signature, so only the signature check can reject it.
    /// </summary>
    public static string TamperPayload(string token, string claim, string value)
    {
        var parts = token.Split('.');
        var payload = JsonNode.Parse(Base64UrlEncoder.Decode(parts[1]))!.AsObject();
        payload[claim] = value;
        parts[1] = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(payload.ToJsonString()));
        return string.Join('.', parts);
    }
}
