using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Auth;
using QuotesApi.Contracts;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Endpoints;

public static class AuthEndpointExtensions
{
    // Checked when the email is unknown, so both failure cases take about the same time.
    private static readonly Lazy<string> DummyHash =
        new(() => BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString()));

    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");

        auth.MapPost("/login", async Task<Results<Ok<LoginResponse>, UnauthorizedHttpResult>> (
            LoginRequest request,
            ApplicationDbContext dbContext,
            TokenService tokenService,
            CancellationToken cancellationToken) =>
        {
            var email = User.NormalizeEmail(request.Email);
            var user = await dbContext.Users
                .AsNoTracking()
                .SingleOrDefaultAsync(item => item.Email == email, cancellationToken);

            var passwordIsValid = BCrypt.Net.BCrypt.Verify(
                request.Password, user?.PasswordHash ?? DummyHash.Value);

            // Same response for an unknown email and a wrong password.
            if (user is null || !passwordIsValid)
            {
                return TypedResults.Unauthorized();
            }

            var tokens = tokenService.Issue(user);
            return TypedResults.Ok(new LoginResponse(
                tokens.AccessToken, tokens.RefreshToken, tokens.ExpiresInSeconds));
        })
        .WithName("Login")
        .WithSummary("Log in with email and password and receive a JWT access token")
        .ProducesValidationProblem();

        return app;
    }
}
