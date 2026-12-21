using Microsoft.EntityFrameworkCore;
using QuotesApi.Auth;
using QuotesApi.Models;

namespace Quotes.Tests.Integration.Support;

/// <summary>Read-side helpers for asserting persisted state.</summary>
public static class TestData
{
    public const string SecondUserEmail = "second.user@example.com";
    public const string SecondUserPassword = "Another-Strong-Password-2";

    public static Task<int> GetUserIdAsync(
        this IntegrationWebApplicationFactory factory,
        string email = IntegrationWebApplicationFactory.TestEmail) =>
        factory.WithDbContextAsync(db =>
            db.Users.Where(user => user.Email == email).Select(user => user.Id).SingleAsync());

    /// <summary>The stored row for a raw refresh token (looked up by its SHA-256 hash).</summary>
    public static Task<RefreshToken> GetRefreshTokenRowAsync(
        this IntegrationWebApplicationFactory factory, string rawToken)
    {
        var hash = TokenService.HashRefreshToken(rawToken);
        return factory.WithDbContextAsync(db =>
            db.RefreshTokens.AsNoTracking().SingleAsync(token => token.Token == hash));
    }

    public static Task<List<RefreshToken>> GetRefreshTokensAsync(this IntegrationWebApplicationFactory factory) =>
        factory.WithDbContextAsync(db =>
            db.RefreshTokens.AsNoTracking().OrderBy(token => token.Id).ToListAsync());

    /// <summary>(CollectionId, QuoteId, AddedAt) of every stored collection item.</summary>
    public static Task<List<(int CollectionId, int QuoteId, DateTime AddedAt)>> GetCollectionItemsAsync(
        this IntegrationWebApplicationFactory factory) =>
        factory.WithDbContextAsync(async db =>
        {
            var collections = await db.Collections.AsNoTracking().ToListAsync();
            return collections
                .SelectMany(collection => collection.Items.Select(item =>
                    (collection.Id, item.QuoteId, item.AddedAt)))
                .OrderBy(item => item.Id).ThenBy(item => item.QuoteId)
                .ToList();
        });
}
