
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Auth;
using QuotesApi.Contracts;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Endpoints;

public static class AuthEndpointExtensions
{
    private static readonly Lazy<string> DummyHash =
        new(() => BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString()));

    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");

        // LOGIN
        auth.MapPost("/login", async Task<Results<Ok<LoginResponse>, UnauthorizedHttpResult>> (
            LoginRequest request,
            ApplicationDbContext dbContext,
            TokenService tokenService,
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

            var tokens = tokenService.Issue(user);

            dbContext.RefreshTokens.Add(new RefreshToken(
                tokens.RefreshTokenHash,
                user.Id,
                tokens.FamilyId,
                DateTime.UtcNow.Add(TokenService.RefreshTokenLifetime)));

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
            ILoggerFactory loggerFactory,
            CancellationToken cancellationToken) =>
        {
            var logger = loggerFactory.CreateLogger("RefreshTokenSecurity");
            var now = DateTime.UtcNow;
            var tokenHash = TokenService.HashRefreshToken(request.RefreshToken);

            var oldToken = await dbContext.RefreshTokens
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    token => token.Token == tokenHash,
                    cancellationToken);

            if (oldToken is null)
                return TypedResults.Unauthorized();

            // Detect reuse of a previously rotated token.
            if (oldToken.IsRevoked)
            {
                if (oldToken.ReplacedByToken is not null)
                {
                    await using var transaction =
                        await dbContext.Database.BeginTransactionAsync(cancellationToken);

                    await dbContext.RefreshTokens
                        .Where(token =>
                            token.FamilyId == oldToken.FamilyId &&
                            token.RevokedAt == null)
                        .ExecuteUpdateAsync(
                            setters => setters.SetProperty(
                                token => token.RevokedAt,
                                (DateTime?)now),
                            cancellationToken);

                    await transaction.CommitAsync(cancellationToken);

                    logger.LogWarning(
                        "SECURITY EVENT: Refresh token reuse detected. UserId: {UserId}, FamilyId: {FamilyId}",
                        oldToken.UserId,
                        oldToken.FamilyId);
                }

                return TypedResults.Unauthorized();
            }

            if (oldToken.IsExpired(now))
                return TypedResults.Unauthorized();

            var user = await dbContext.Users
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == oldToken.UserId,
                    cancellationToken);

            if (user is null)
                return TypedResults.Unauthorized();

            var tokens = tokenService.Issue(user, oldToken.FamilyId);

            // Consume the old token and save its replacement atomically.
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

            if (consumed == 0)
            {
                var latest = await dbContext.RefreshTokens
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        token => token.Id == oldToken.Id,
                        cancellationToken);

                if (latest?.ReplacedByToken is not null)
                {
                    await dbContext.RefreshTokens
                        .Where(token =>
                            token.FamilyId == oldToken.FamilyId &&
                            token.RevokedAt == null)
                        .ExecuteUpdateAsync(
                            setters => setters.SetProperty(
                                token => token.RevokedAt,
                                (DateTime?)now),
                            cancellationToken);

                    logger.LogWarning(
                        "SECURITY EVENT: Concurrent refresh token reuse detected. UserId: {UserId}, FamilyId: {FamilyId}",
                        oldToken.UserId,
                        oldToken.FamilyId);
                }

                await rotationTransaction.CommitAsync(cancellationToken);

                return TypedResults.Unauthorized();
            }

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
            CancellationToken cancellationToken) =>
        {
            var tokenHash = TokenService.HashRefreshToken(request.RefreshToken);

            var token = await dbContext.RefreshTokens
                .SingleOrDefaultAsync(
                    item => item.Token == tokenHash,
                    cancellationToken);

            if (token is null || token.IsRevoked)
                return TypedResults.Unauthorized();

            token.Revoke(DateTime.UtcNow);

            await dbContext.SaveChangesAsync(cancellationToken);

            return TypedResults.Ok();
        })
        .WithName("Logout")
        .WithSummary("Revoke a refresh token")
        .ProducesValidationProblem();

        return app;
    }
}
