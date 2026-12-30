using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;

namespace QuotesApi.Tests;
public static class AuthTestHelpers
{
    // Test-only settings, injected through in-memory configuration by the test factories.
    public const string Issuer = "QuotesApi.Tests";
    public const string Audience = "QuotesApi.Tests";
    public const string Key = "test-only-signing-key-that-is-at-least-256-bits-long";

    public const string TestEmail = "tester@example.com";
    public const string TestPassword = "Correct-Horse-Battery-Staple-1";

    public static Dictionary<string, string?> JwtSettings => new()
    {
        ["Jwt:Issuer"] = Issuer,
        ["Jwt:Audience"] = Audience,
        ["Jwt:Key"] = Key,
        ["Jwt:AccessTokenLifetime"] = "00:15:00"
    };

public static string CreateTokenWithScopes(params string[] scopes)
    => CreateTokenWithSubject("1", scopes);

public static string CreateTokenWithSubject(
    string subject,
    params string[] scopes)
{
    var claims = new List<Claim>
    {
        new Claim(JwtRegisteredClaimNames.Sub, subject),
        new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
    };

    claims.AddRange(scopes.Select(
        scope => new Claim("scope", scope)));

    var now = DateTime.UtcNow;

    return new JsonWebTokenHandler().CreateToken(
        new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(15),
            SigningCredentials = new SigningCredentials(
                TokenService.CreateSigningKey(Key),
                SecurityAlgorithms.HmacSha256)
        });
}
    // The app's DevelopmentUserSeeder creates this user (BCrypt-hashed) at startup.
    // WebApplicationFactory runs in the Development environment by default.
    public static Dictionary<string, string?> SeedUserSettings => new()
    {
        ["SeedUser:Email"] = TestEmail,
        ["SeedUser:Password"] = TestPassword
    };

    /// <summary>Logs in through POST /api/auth/login and returns the access token.</summary>
    public static async Task<string> LoginAsync(this WebApplicationFactory<Program> factory, HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/login", new { email = TestEmail, password = TestPassword });
        response.EnsureSuccessStatusCode();

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("access_token").GetString()!;
    }

    /// <summary>Creates a client that sends a valid bearer token on every request.</summary>
    public static async Task<HttpClient> CreateAuthenticatedClientAsync(this WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        var token = await factory.LoginAsync(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>
    /// A correctly signed 15-minute token whose expiry is already in the past,
    /// by <paramref name="expiredFor"/> (default 5 minutes).
    /// </summary>
    public static string CreateExpiredToken(TimeSpan? expiredFor = null)
    {
        var expires = DateTime.UtcNow - (expiredFor ?? TimeSpan.FromMinutes(5));
        var issuedAt = expires.AddMinutes(-15);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, "1")]),
            IssuedAt = issuedAt,
            NotBefore = issuedAt,
            Expires = expires,
            SigningCredentials = new SigningCredentials(
                TokenService.CreateSigningKey(Key), SecurityAlgorithms.HmacSha256)
        });
    }
}
