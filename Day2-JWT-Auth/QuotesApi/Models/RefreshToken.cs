namespace QuotesApi.Models;

/// <summary>
/// A server-side refresh-token record (table RefreshTokens).
/// Each token is single-use: a successful refresh revokes it and links it to its
/// replacement, so every login produces a chain of tokens that share one FamilyId.
/// </summary>
public sealed class RefreshToken
{
    public int Id { get; private set; }

    /// <summary>SHA-256 hash of the raw token (TokenService.HashRefreshToken). The raw value is never stored.</summary>
    public string Token { get; private set; } = string.Empty;

    public int UserId { get; private set; }
    public User User { get; private set; } = null!;

    /// <summary>UTC issue time + TokenService.RefreshTokenLifetime (7 days).</summary>
    public DateTime ExpiresAt { get; private set; }

    /// <summary>Set when the token is rotated, logged out, or revoked with its family after reuse.</summary>
    public DateTime? RevokedAt { get; private set; }

    /// <summary>
    /// Hash of the token that replaced this one during rotation. A revoked token
    /// with a replacement was already redeemed, so presenting it again is reuse.
    /// Logout and family-wide revocation leave this null.
    /// </summary>
    public string? ReplacedByToken { get; private set; }

    /// <summary>Shared by every token descended from one login; the unit of reuse revocation.</summary>
    public Guid FamilyId { get; private set; }

    private RefreshToken() { }

    public RefreshToken(string token, int userId, Guid familyId, DateTime expiresAt)
    {
        Token = token;
        UserId = userId;
        FamilyId = familyId;
        ExpiresAt = expiresAt;
    }

    public bool IsExpired(DateTime now) => ExpiresAt <= now;

    public bool IsRevoked => RevokedAt.HasValue;

    public bool WasRotated => IsRevoked && ReplacedByToken is not null;

    public void Revoke(DateTime now, string? replacedByToken = null)
    {
        RevokedAt ??= now;
        ReplacedByToken ??= replacedByToken;
    }
}
