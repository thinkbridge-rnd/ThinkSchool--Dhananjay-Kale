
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

    /// <summary>Logger category for refresh-token security events.</summary>
    public const string SecurityLogCategory = RefreshTokenService.SecurityLogCategory;

    /// <summary>A rotated (already redeemed) refresh token was presented again.</summary>
    public static readonly EventId RefreshTokenReuseDetected =
        RefreshTokenService.RefreshTokenReuseDetected;

    /// <summary>A concurrent request redeemed the token between lookup and consumption.</summary>
    public static readonly EventId ConcurrentRefreshTokenReuseDetected =
        RefreshTokenService.ConcurrentRefreshTokenReuseDetected;

    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");

        // LOGIN
        auth.MapPost("/login", async Task<Results<Ok<LoginResponse>, UnauthorizedHttpResult>> (
            LoginRequest request,
            ApplicationDbContext dbContext,
            RefreshTokenService refreshTokens,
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

            // A login starts a new token family; refresh-token times come from IClock.
            var tokens = await refreshTokens.StartSessionAsync(user, cancellationToken);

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
            RefreshTokenService refreshTokens,
            CancellationToken cancellationToken) =>
        {
            // Rotation, expiry and reuse detection live in RefreshTokenService.
            // Every rejection is a plain 401 so the reason is not disclosed.
            var result = await refreshTokens.RefreshAsync(request.RefreshToken, cancellationToken);

            if (!result.Succeeded)
                return TypedResults.Unauthorized();

            return TypedResults.Ok(new RefreshResponse(
                result.Tokens!.AccessToken,
                result.Tokens.RefreshToken,
                result.Tokens.ExpiresInSeconds));
        })
        .WithName("Refresh")
        .WithSummary("Rotate a refresh token and issue a new token pair")
        .ProducesValidationProblem();

        // LOGOUT
        auth.MapPost("/logout", async Task<Results<Ok, UnauthorizedHttpResult>> (
            LogoutRequest request,
            RefreshTokenService refreshTokens,
            CancellationToken cancellationToken) =>
        {
            // Logout revokes without a replacement. A later refresh with this token
            // is rejected as revoked but is not treated as reuse.
            return await refreshTokens.RevokeAsync(request.RefreshToken, cancellationToken)
                ? TypedResults.Ok()
                : TypedResults.Unauthorized();
        })
        .WithName("Logout")
        .WithSummary("Revoke a refresh token")
        .ProducesValidationProblem();

        return app;
    }
}
