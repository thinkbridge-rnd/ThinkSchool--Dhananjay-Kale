namespace QuotesApi.Models;

public sealed class RefreshToken
{
    public int Id { get; private set; }
    public string Token { get; private set; } = string.Empty;
    public int UserId { get; private set; }
    public User User { get; private set; } = null!;
    public DateTime ExpiresAt { get; private set; }
    public DateTime? RevokedAt { get; private set; }
    public string? ReplacedByToken { get; private set; }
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
