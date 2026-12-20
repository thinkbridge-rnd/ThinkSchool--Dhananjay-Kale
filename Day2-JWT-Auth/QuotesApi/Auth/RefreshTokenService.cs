using Microsoft.EntityFrameworkCore;
using QuotesApi.Abstractions;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Auth;

/// <summary>Why a refresh request succeeded or was rejected.</summary>
public enum RefreshOutcome
{
    /// <summary>The token was consumed and a replacement pair was issued.</summary>
    Rotated,

    /// <summary>No stored token has this hash (unknown, malformed or forged).</summary>
    UnknownToken,

    /// <summary>The token was revoked without a replacement (logout or family revocation).</summary>
    RevokedToken,

    /// <summary>An already-rotated token was presented again; its family was revoked.</summary>
    ReuseDetected,

    /// <summary>The token reached its 7-day expiry.</summary>
    ExpiredToken,

    /// <summary>The token's user no longer exists.</summary>
    UnknownUser,

    /// <summary>A concurrent request rotated the token first; its family was revoked.</summary>
    ConcurrentReuseDetected,

    /// <summary>The token was revoked or expired by another request between lookup and consumption.</summary>
    ConcurrentlyInvalidated
}

public sealed record RefreshResult(RefreshOutcome Outcome, IssuedTokens? Tokens)
{
    public bool Succeeded => Outcome == RefreshOutcome.Rotated;
}

/// <summary>
/// The server-side refresh-token workflow: starting a token family at login,
/// single-use rotation with reuse detection, and logout. All refresh-token times
/// come from <see cref="IClock"/>.
/// </summary>
public sealed class RefreshTokenService(
    ApplicationDbContext dbContext,
    TokenService tokenService,
    IClock clock,
    ILoggerFactory loggerFactory)
{
    /// <summary>Logger category for refresh-token security events.</summary>
    public const string SecurityLogCategory = "RefreshTokenSecurity";

    /// <summary>A rotated (already redeemed) refresh token was presented again.</summary>
    public static readonly EventId RefreshTokenReuseDetected =
        new(4001, nameof(RefreshTokenReuseDetected));

    /// <summary>A concurrent request redeemed the token between lookup and consumption.</summary>
    public static readonly EventId ConcurrentRefreshTokenReuseDetected =
        new(4002, nameof(ConcurrentRefreshTokenReuseDetected));

    private readonly ILogger _logger = loggerFactory.CreateLogger(SecurityLogCategory);

    /// <summary>
    /// Issues a token pair for an authenticated user and starts a new token family.
    /// Only the hash is stored; the raw refresh token is returned to the client once.
    /// </summary>
    public async Task<IssuedTokens> StartSessionAsync(User user, CancellationToken cancellationToken)
    {
        var tokens = tokenService.Issue(user);
        var now = clock.UtcNow.UtcDateTime;

        dbContext.RefreshTokens.Add(new RefreshToken(
            tokens.RefreshTokenHash,
            user.Id,
            tokens.FamilyId,
            now.Add(TokenService.RefreshTokenLifetime)));

        await dbContext.SaveChangesAsync(cancellationToken);

        return tokens;
    }

    /// <summary>Redeems a raw refresh token once, rotating it within its family.</summary>
    public async Task<RefreshResult> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;

        // The client sends the raw token; the server only knows its hash.
        var tokenHash = TokenService.HashRefreshToken(refreshToken);

        var oldToken = await dbContext.RefreshTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(
                token => token.Token == tokenHash,
                cancellationToken);

        // 1. The token must exist.
        if (oldToken is null)
            return Rejected(RefreshOutcome.UnknownToken);

        // 2. Revoked tokens are rejected. A revoked token that has a replacement
        //    was already redeemed: presenting it again means it was stolen or
        //    replayed. Since we cannot tell the attacker from the user, revoke
        //    the whole family. Every session from that login ends and the user
        //    must log in again.
        if (oldToken.IsRevoked)
        {
            if (!oldToken.WasRotated)
                return Rejected(RefreshOutcome.RevokedToken);

            // A single set-based UPDATE is atomic on its own; no explicit
            // transaction is needed.
            await RevokeFamilyAsync(oldToken.FamilyId, now, cancellationToken);

            // Security event: ids only, never the raw token or its hash.
            _logger.LogWarning(
                RefreshTokenReuseDetected,
                "SECURITY EVENT: Refresh token reuse detected. UserId: {UserId}, FamilyId: {FamilyId}",
                oldToken.UserId,
                oldToken.FamilyId);

            return Rejected(RefreshOutcome.ReuseDetected);
        }

        // 3. Expired tokens are rejected (ExpiresAt = issue time + 7 days).
        if (oldToken.IsExpired(now))
            return Rejected(RefreshOutcome.ExpiredToken);

        var user = await dbContext.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == oldToken.UserId,
                cancellationToken);

        if (user is null)
            return Rejected(RefreshOutcome.UnknownUser);

        // 4. Issue the replacement pair in the same family.
        var tokens = tokenService.Issue(user, oldToken.FamilyId);

        // 5. Single-use rotation: revoke the old token, record its replacement's
        //    hash and insert the replacement in one transaction. The UPDATE is
        //    conditional (still active, not expired), so if two requests race
        //    with the same token, only one can change the row.
        await using var rotationTransaction =
            await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var consumed = await dbContext.RefreshTokens
            .Where(token =>
                token.Id == oldToken.Id &&
                token.RevokedAt == null &&
                token.ExpiresAt > now)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.RevokedAt, (DateTime?)now)
                    .SetProperty(
                        token => token.ReplacedByToken,
                        tokens.RefreshTokenHash),
                cancellationToken);

        // Nothing changed: another request changed this token after we read it.
        if (consumed == 0)
        {
            var latest = await dbContext.RefreshTokens
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    token => token.Id == oldToken.Id,
                    cancellationToken);

            var outcome = RefreshOutcome.ConcurrentlyInvalidated;

            // The other request rotated it, so this is a second redemption:
            // treat it as reuse and revoke the family.
            if (latest?.ReplacedByToken is not null)
            {
                await RevokeFamilyAsync(oldToken.FamilyId, now, cancellationToken);

                _logger.LogWarning(
                    ConcurrentRefreshTokenReuseDetected,
                    "SECURITY EVENT: Concurrent refresh token reuse detected. UserId: {UserId}, FamilyId: {FamilyId}",
                    oldToken.UserId,
                    oldToken.FamilyId);

                outcome = RefreshOutcome.ConcurrentReuseDetected;
            }

            await rotationTransaction.CommitAsync(cancellationToken);

            return Rejected(outcome);
        }

        // The replacement gets a fresh 7-day lifetime from the same `now` that
        // stamped the old token's RevokedAt.
        dbContext.RefreshTokens.Add(new RefreshToken(
            tokens.RefreshTokenHash,
            user.Id,
            oldToken.FamilyId,
            now.Add(TokenService.RefreshTokenLifetime)));

        await dbContext.SaveChangesAsync(cancellationToken);

        await rotationTransaction.CommitAsync(cancellationToken);

        return new RefreshResult(RefreshOutcome.Rotated, tokens);
    }

    /// <summary>
    /// Logs out by revoking an active token without a replacement. A later refresh
    /// with it is rejected as revoked but is not treated as reuse.
    /// Returns false when the token is unknown or already revoked.
    /// </summary>
    public async Task<bool> RevokeAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var tokenHash = TokenService.HashRefreshToken(refreshToken);

        var token = await dbContext.RefreshTokens
            .SingleOrDefaultAsync(
                item => item.Token == tokenHash,
                cancellationToken);

        if (token is null || token.IsRevoked)
            return false;

        token.Revoke(clock.UtcNow.UtcDateTime);

        await dbContext.SaveChangesAsync(cancellationToken);

        return true;
    }

    private static RefreshResult Rejected(RefreshOutcome outcome) => new(outcome, null);

    // Revokes every still-active token in a family with one set-based UPDATE.
    // Rows that are already revoked keep their original RevokedAt and
    // ReplacedByToken, so the rotation chain stays intact for auditing.
    private Task<int> RevokeFamilyAsync(
        Guid familyId,
        DateTime now,
        CancellationToken cancellationToken) =>
        dbContext.RefreshTokens
            .Where(token =>
                token.FamilyId == familyId &&
                token.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    token => token.RevokedAt,
                    (DateTime?)now),
                cancellationToken);
}
