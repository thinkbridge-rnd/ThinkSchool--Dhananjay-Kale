using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Support;
using QuotesApi.Auth;

namespace Quotes.Tests.Integration;

/// <summary>
/// The real JWT bearer pipeline and the QuotesWrite / CollectionsWrite policies.
/// 401 = no or invalid credentials; 403 = valid token without the required scope.
/// Every rejected request must leave the database unchanged.
/// </summary>
[Collection("SQL Server collection")]
public sealed class AuthorizationIntegrationTests : IAsyncLifetime
{
    private readonly MsSqlContainerFixture _fixture;
    private SqlServerTestDatabase? _database;
    private IntegrationWebApplicationFactory? _factory;

    public AuthorizationIntegrationTests(MsSqlContainerFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _database = await SqlServerTestDatabase.CreateAsync(_fixture);

        _factory = new IntegrationWebApplicationFactory(
            _database.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        _factory?.Dispose();

        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }
    private const string DifferentKey = "a-completely-different-signing-key-of-32-bytes!";

    public static TheoryData<string> ProtectedRoutes =>
    [
        "create-quote", "update-quote", "delete-quote",
        "create-collection", "add-collection-item", "remove-collection-item"
    ];

    /// <summary>
    /// A quote, a second quote and a collection (containing the first quote),
    /// all owned by the seeded user, so every protected route has a real target.
    /// </summary>
    private sealed record Arranged(int QuoteId, int OtherQuoteId, int CollectionId, int OwnerId);

    private static async Task<Arranged> ArrangeAsync(IntegrationWebApplicationFactory factory)
    {
        var (owner, _) = await factory.CreateAuthenticatedClientAsync();
        using (owner)
        {
            var quote = await owner.CreateQuoteAsync(author: "Original Author");
            var other = await owner.CreateQuoteAsync(author: "Other Author");
            var collection = await owner.CreateCollectionAsync("Owner Collection");
            Assert.Equal(HttpStatusCode.OK, (await owner.AddCollectionItemAsync(collection.Id, quote.Id)).StatusCode);
            return new Arranged(quote.Id, other.Id, collection.Id, await factory.GetUserIdAsync());
        }
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string route, Arranged a) => route switch
    {
        "create-quote" => client.PostAsJsonAsync("/api/quotes", new { author = "Intruder", text = "Should not be stored." }),
        "update-quote" => client.PutAsJsonAsync($"/api/quotes/{a.QuoteId}", new { author = "Intruder" }),
        "delete-quote" => client.DeleteAsync($"/api/quotes/{a.QuoteId}"),
        "create-collection" => client.PostAsJsonAsync("/api/collections", new { name = "Intruder Collection" }),
        "add-collection-item" => client.AddCollectionItemAsync(a.CollectionId, a.OtherQuoteId),
        "remove-collection-item" => client.RemoveCollectionItemAsync(a.CollectionId, a.QuoteId),
        _ => throw new ArgumentOutOfRangeException(nameof(route))
    };

    /// <summary>Everything the protected routes could change, as one comparable string.</summary>
    private static async Task<string> SnapshotAsync(IntegrationWebApplicationFactory factory)
    {
        var quotes = await factory.WithDbContextAsync(db => db.Quotes.IgnoreQueryFilters().AsNoTracking()
            .OrderBy(q => q.Id).Select(q => $"{q.Id}:{q.Author}:{q.IsDeleted}").ToListAsync());
        var collections = await factory.WithDbContextAsync(db => db.Collections.AsNoTracking()
            .OrderBy(c => c.Id).Select(c => $"{c.Id}:{c.Name}:{c.OwnerId}").ToListAsync());
        var items = (await factory.GetCollectionItemsAsync()).Select(i => $"{i.CollectionId}:{i.QuoteId}");
        return string.Join("|", quotes.Concat(collections).Concat(items));
    }

    // ---- 401: no or invalid credentials --------------------------------------

    [Theory]
    [MemberData(nameof(ProtectedRoutes))]
    public async Task ProtectedEndpoint_WithoutToken_ReturnsUnauthorizedAndChangesNothing(string route)
    {
        var factory = _factory!;
        var arranged = await ArrangeAsync(factory);
        var before = await SnapshotAsync(factory);
        using var anonymous = factory.CreateClient();

        var response = await SendAsync(anonymous, route, arranged);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized);
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
        Assert.Equal(before, await SnapshotAsync(factory));
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("tampered-payload")]
    [InlineData("different-signing-key")]
    [InlineData("unsigned")]
    [InlineData("wrong-issuer")]
    [InlineData("wrong-audience")]
    public async Task CreateQuote_WithInvalidAccessToken_ReturnsUnauthorized(string kind)
    {
        var factory = _factory!;
        using var loginClient = factory.CreateClient();
        var realToken = (await loginClient.LoginAsync()).AccessToken;
        var options = factory.JwtOptions;
        var sub = (await factory.GetUserIdAsync()).ToString();
        string[] scopes = [ApiPolicies.QuotesWriteScope];

        var token = kind switch
        {
            "malformed" => "not-a-jwt",
            // Same signature, different subject: only the signature check can catch it.
            "tampered-payload" => JwtTestTokens.TamperPayload(realToken, "sub", "999"),
            "different-signing-key" => JwtTestTokens.Create(options, sub, scopes, signingKey: DifferentKey),
            "unsigned" => JwtTestTokens.Create(options, sub, scopes, sign: false),
            "wrong-issuer" => JwtTestTokens.Create(options, sub, scopes, issuer: "someone-else"),
            "wrong-audience" => JwtTestTokens.Create(options, sub, scopes, audience: "someone-else"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        using var client = factory.CreateClient().UseBearer(token);

        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Forged", text = "Should not be stored." });

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized);
        Assert.Equal(0, await factory.WithDbContextAsync(db => db.Quotes.IgnoreQueryFilters().CountAsync()));
    }

    [Theory]
    [InlineData(300)] // expired five minutes ago
    [InlineData(2)]   // expired two seconds ago: ClockSkew is zero
    public async Task CreateQuote_WithExpiredAccessToken_ReturnsUnauthorized(int expiredSecondsAgo)
    {
        var factory = _factory!;
        using var disposeAtEnd = factory.CreateClient();
        var token = JwtTestTokens.Create(
            factory.JwtOptions,
            (await factory.GetUserIdAsync()).ToString(),
            [ApiPolicies.QuotesWriteScope],
            expires: DateTime.UtcNow.AddSeconds(-expiredSecondsAgo));
        using var client = factory.CreateClient().UseBearer(token);

        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Late", text = "Should not be stored." });

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized);
        // RFC 6750 error code only; the description text is framework-generated.
        Assert.Contains("error=\"invalid_token\"", Assert.Single(response.Headers.WwwAuthenticate).Parameter);
        Assert.Equal(0, await factory.WithDbContextAsync(db => db.Quotes.IgnoreQueryFilters().CountAsync()));
    }

    // Control for the two tests above: the same token builder with a future
    // expiry is accepted, so their 401s come only from the property under test.
    [Fact]
    public async Task CreateQuote_WithValidMintedToken_ReturnsCreated()
    {
        var factory = _factory!;
        using var disposeAtEnd = factory.CreateClient();
        var token = JwtTestTokens.Create(
            factory.JwtOptions,
            (await factory.GetUserIdAsync()).ToString(),
            [ApiPolicies.QuotesWriteScope]);
        using var client = factory.CreateClient().UseBearer(token);

        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Minted", text = "Accepted by the real pipeline." });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // ---- 403: authenticated, but not allowed -----------------------------------

    [Theory]
    [MemberData(nameof(ProtectedRoutes))]
    public async Task ProtectedEndpoint_WithoutRequiredScope_ReturnsForbiddenAndChangesNothing(string route)
    {
        var factory = _factory!;
        var arranged = await ArrangeAsync(factory);
        var before = await SnapshotAsync(factory);

        // Valid token for the real owner, but carrying only the *other* scope.
        var otherScope = route.Contains("quote") && !route.Contains("collection")
            ? ApiPolicies.CollectionsWriteScope
            : ApiPolicies.QuotesWriteScope;
        var token = JwtTestTokens.Create(factory.JwtOptions, arranged.OwnerId.ToString(), [otherScope]);
        using var client = factory.CreateClient().UseBearer(token);

        var response = await SendAsync(client, route, arranged);

        await response.AssertProblemAsync(HttpStatusCode.Forbidden);
        Assert.Equal(before, await SnapshotAsync(factory));
    }

    [Fact]
    public async Task CreateCollection_WithNonNumericSubClaim_ReturnsForbidden()
    {
        var factory = _factory!;
        using var disposeAtEnd = factory.CreateClient();
        var token = JwtTestTokens.Create(factory.JwtOptions, "not-a-number", [ApiPolicies.CollectionsWriteScope]);
        using var client = factory.CreateClient().UseBearer(token);

        var response = await client.PostAsJsonAsync("/api/collections", new { name = "No Owner" });

        // Passes the scope policy; rejected by the endpoint's own owner check.
        await response.AssertProblemAsync(HttpStatusCode.Forbidden);
        Assert.Equal(0, await factory.WithDbContextAsync(db => db.Collections.CountAsync()));
    }
}
