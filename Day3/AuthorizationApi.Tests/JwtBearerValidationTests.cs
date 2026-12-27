using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AuthorizationApi.Tests;

/// <summary>
/// Sends signed JWTs through the JWT bearer handler exactly as Program configures it.
/// AuthorizationPolicyTests replaces authentication with a header-based test scheme,
/// so only these tests fail if issuer, audience, signature or lifetime validation breaks.
/// </summary>
public sealed class JwtBearerValidationTests(
    JwtBearerValidationTests.RealJwtApiFactory factory)
    : IClassFixture<JwtBearerValidationTests.RealJwtApiFactory>
{
    private const string Issuer = "AuthorizationApi.Tests.Issuer";
    private const string Audience = "AuthorizationApi.Tests.Audience";
    private const string SigningKey = "test-only-signing-key-with-at-least-256-bits";

    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task EditQuotes_WithValidToken_Returns200()
    {
        using var response = await GetEditQuotesAsync(CreateToken());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task DeleteCollection_WithValidOwnerToken_Returns200()
    {
        // The ownership handler reads the raw "sub" claim, so this also fails if
        // the bearer handler starts renaming inbound claims.
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/collections/1");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken());

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task EditQuotes_WithWrongIssuer_Returns401()
    {
        using var response = await GetEditQuotesAsync(CreateToken(issuer: "untrusted-issuer"));

        AssertInvalidToken(response, "issuer 'untrusted-issuer' is invalid");
    }

    [Fact]
    public async Task EditQuotes_WithWrongAudience_Returns401()
    {
        using var response = await GetEditQuotesAsync(CreateToken(audience: "another-api"));

        AssertInvalidToken(response, "audience 'another-api' is invalid");
    }

    [Fact]
    public async Task EditQuotes_WithWrongSigningKey_Returns401()
    {
        using var response = await GetEditQuotesAsync(
            CreateToken(signingKey: "attacker-signing-key-with-at-least-256-bits"));

        AssertInvalidToken(response, "signature");
    }

    [Fact]
    public async Task EditQuotes_WithTokenExpiredSecondsAgo_Returns401()
    {
        // Well inside the default five-minute clock skew, so this also fails if
        // ClockSkew = TimeSpan.Zero is removed.
        using var response = await GetEditQuotesAsync(
            CreateToken(expires: DateTime.UtcNow.AddSeconds(-10)));

        AssertInvalidToken(response, "token expired");
    }

    private async Task<HttpResponseMessage> GetEditQuotesAsync(string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/quotes/edit");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return await _client.SendAsync(request);
    }

    // Checking the reason proves the token was rejected by the intended rule.
    private static void AssertInvalidToken(HttpResponseMessage response, string expectedReason)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", challenge.Scheme);
        Assert.Contains("error=\"invalid_token\"", challenge.Parameter);
        Assert.Contains(expectedReason, challenge.Parameter);
    }

    // Every default is valid, so each rejection test changes exactly one property.
    private static string CreateToken(
        string issuer = Issuer,
        string audience = Audience,
        string signingKey = SigningKey,
        DateTime? expires = null)
    {
        var expiresAt = expires ?? DateTime.UtcNow.AddMinutes(5);

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", "101"),
                new Claim("scope", "quotes.write")
            ]),
            IssuedAt = expiresAt.AddMinutes(-10),
            NotBefore = expiresAt.AddMinutes(-10),
            Expires = expiresAt,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
                SecurityAlgorithms.HmacSha256)
        });
    }

    /// <summary>Supplies test JWT settings only; no authentication service is replaced.</summary>
    public sealed class RealJwtApiFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // UseSetting values are visible when Program reads the Jwt section.
            builder.UseSetting("Jwt:Issuer", Issuer);
            builder.UseSetting("Jwt:Audience", Audience);
            builder.UseSetting("Jwt:Key", SigningKey);
        }
    }
}
