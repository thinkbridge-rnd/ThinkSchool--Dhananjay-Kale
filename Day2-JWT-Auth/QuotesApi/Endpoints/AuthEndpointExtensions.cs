
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Abstractions;
using QuotesApi.Auth;
using QuotesApi.Contracts;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Endpoints;

public static class AuthEndpointExtensions
{
    private static readonly Lazy<string> DummyHash =
        new(() => BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString()));

    /// <summary>Logger category for refresh-token security events.</summary>
    public const string SecurityLogCategory = "RefreshTokenSecurity";

    /// <summary>A rotated (already redeemed) refresh token was presented again.</summary>
    public static readonly EventId RefreshTokenReuseDetected =
        new(4001, nameof(RefreshTokenReuseDetected));

    /// <summary>A concurrent request redeemed the token between lookup and consumption.</summary>
    public static readonly EventId ConcurrentRefreshTokenReuseDetected =
        new(4002, nameof(ConcurrentRefreshTokenReuseDetected));

    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");

        // LOGIN
        auth.MapPost("/login", async Task<Results<Ok<LoginResponse>, UnauthorizedHttpResult>> (
            LoginRequest request,
            ApplicationDbContext dbContext,
            TokenService tokenService,
            IClock clock,
            CancellationToken cancellationToken) =>
        {
            var email = User.NormalizeEmail(request.Email);

            var user = await dbContext.Users
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Email == email,
                    cancellationToken);

            var passwordIsValid = BCrypt.Net.BCrypt.Verify(
                request.Password,
                user?.PasswordHash ?? DummyHash.Value);

            if (user is null || !passwordIsValid)
                return TypedResults.Unauthorized();

            // A login starts a new token family. Only the hash is stored; the raw
            // refresh token is returned to the client once and never persisted.
            var tokens = tokenService.Issue(user);

            // Refresh-token times come from IClock (the same clock refresh and
            // logout use), so the 7-day lifetime can be tested exactly.
            var now = clock.UtcNow.UtcDateTime;

            dbContext.RefreshTokens.Add(new RefreshToken(
                tokens.RefreshTokenHash,
                user.Id,
                tokens.FamilyId,
                now.Add(TokenService.RefreshTokenLifetime)));

            await dbContext.SaveChangesAsync(cancellationToken);

            return TypedResults.Ok(new LoginResponse(
                tokens.AccessToken,
                tokens.RefreshToken,
                tokens.ExpiresInSeconds));
        })
        .WithName("Login")
        .WithSummary("Log in and receive access and refresh tokens")
        .ProducesValidationProblem();

        // REFRESH
        auth.MapPost("/refresh", async Task<Results<Ok<RefreshResponse>, UnauthorizedHttpResult>> (
            RefreshRequest request,
            ApplicationDbContext dbContext,
            TokenService tokenService,
            IClock clock,
            ILoggerFactory loggerFactory,
            CancellationToken cancellationToken) =>
        {
            var logger = loggerFactory.CreateLogger(SecurityLogCategory);
            var now = clock.UtcNow.UtcDateTime;

            // The client sends the raw token; the server only knows its hash.
            var tokenHash = TokenService.HashRefreshToken(request.RefreshToken);

            var oldToken = await dbContext.RefreshTokens
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    token => token.Token == tokenHash,
                    cancellationToken);

            // 1. The token must exist.
            if (oldToken is null)
                return TypedResults.Unauthorized();

            // 2. Revoked tokens are rejected. A revoked token that has a replacement
            //    was already redeemed: presenting it again means it was stolen or
            //    replayed. Since we cannot tell the attacker from the user, revoke
            //    the whole family. Every session from that login ends and the user
            //    must log in again.
            if (oldToken.IsRevoked)
            {
                if (oldToken.WasRotated)
                {
                    // A single set-based UPDATE is atomic on its own; no explicit
                    // transaction is needed.
                    await RevokeFamilyAsync(dbContext, oldToken.FamilyId, now, cancellationToken);

                    // Security event: ids only, never the raw token or its hash.
                    logger.LogWarning(
                        RefreshTokenReuseDetected,
                        "SECURITY EVENT: Refresh token reuse detected. UserId: {UserId}, FamilyId: {FamilyId}",
                        oldToken.UserId,
                        oldToken.FamilyId);
                }

                return TypedResults.Unauthorized();
            }

            // 3. Expired tokens are rejected (ExpiresAt = issue time + 7 days).
            if (oldToken.IsExpired(now))
                return TypedResults.Unauthorized();

            var user = await dbContext.Users
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == oldToken.UserId,
                    cancellationToken);

            if (user is null)
                return TypedResults.Unauthorized();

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

                // The other request rotated it, so this is a second redemption:
                // treat it as reuse and revoke the family.
                if (latest?.ReplacedByToken is not null)
                {
                    await RevokeFamilyAsync(dbContext, oldToken.FamilyId, now, cancellationToken);

                    logger.LogWarning(
                        ConcurrentRefreshTokenReuseDetected,
                        "SECURITY EVENT: Concurrent refresh token reuse detected. UserId: {UserId}, FamilyId: {FamilyId}",
                        oldToken.UserId,
                        oldToken.FamilyId);
                }

                await rotationTransaction.CommitAsync(cancellationToken);

                return TypedResults.Unauthorized();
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

            return TypedResults.Ok(new RefreshResponse(
                tokens.AccessToken,
                tokens.RefreshToken,
                tokens.ExpiresInSeconds));
        })
        .WithName("Refresh")
        .WithSummary("Rotate a refresh token and issue a new token pair")
        .ProducesValidationProblem();

        // LOGOUT
        auth.MapPost("/logout", async Task<Results<Ok, UnauthorizedHttpResult>> (
            LogoutRequest request,
            ApplicationDbContext dbContext,
            IClock clock,
            CancellationToken cancellationToken) =>
        {
            var tokenHash = TokenService.HashRefreshToken(request.RefreshToken);

            var token = await dbContext.RefreshTokens
                .SingleOrDefaultAsync(
                    item => item.Token == tokenHash,
                    cancellationToken);

            if (token is null || token.IsRevoked)
                return TypedResults.Unauthorized();

            // Logout revokes without a replacement. A later refresh with this token
            // is rejected as revoked but is not treated as reuse (WasRotated is false).
            token.Revoke(clock.UtcNow.UtcDateTime);

            await dbContext.SaveChangesAsync(cancellationToken);

            return TypedResults.Ok();
        })
        .WithName("Logout")
        .WithSummary("Revoke a refresh token")
        .ProducesValidationProblem();

        return app;
    }

    // Revokes every still-active token in a family with one set-based UPDATE.
    // Rows that are already revoked keep their original RevokedAt and
    // ReplacedByToken, so the rotation chain stays intact for auditing.
    private static Task<int> RevokeFamilyAsync(
        ApplicationDbContext dbContext,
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
