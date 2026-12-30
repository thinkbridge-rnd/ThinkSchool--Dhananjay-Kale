using System.Data.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Quotes.Tests.Integration.Support;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

/// <summary>
/// The refresh-token security workflow, end to end through RefreshTokenService:
/// login → rotation → reuse → family revocation, plus every rejection path and the
/// 7-day expiry driven only by the injected FakeClock.
///
/// Real collaborators: TokenService (hashing, CSPRNG tokens) and EF Core on SQL
/// Server (transaction + conditional UPDATE). Substituted with NSubstitute: the
/// logger, which is where the security event leaves the service.
/// </summary>
[Collection("SQL Server collection")]
public sealed class RefreshTokenServiceTests(MsSqlContainerFixture sqlServer)
{
    // Far from real time on purpose: if the service read DateTime.UtcNow instead of
    // IClock, every token issued at this instant would already be expired.
    private static readonly DateTimeOffset LoginTime =
        new(2001, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    // ── Normal workflow and rotation ──────────────────────────────────────────

    [Fact]
    public async Task StartSessionAsync_AuthenticatedUser_PersistsOnlyHashExpiringSevenDaysFromClock()
    {
        // Arrange
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);

        // Act
        var tokens = await sut.StartSessionAsync(user, CancellationToken.None);

        // Assert
        var stored = await database.FindByHashAsync(tokens.RefreshTokenHash);
        stored.Should().NotBeNull();
        stored!.Token.Should().Be(TokenService.HashRefreshToken(tokens.RefreshToken));
        stored.Token.Should().NotBe(tokens.RefreshToken, "the raw token must never be persisted");
        stored.UserId.Should().Be(user.Id);
        stored.FamilyId.Should().Be(tokens.FamilyId);
        stored.ExpiresAt.Should().Be(LoginTime.UtcDateTime.Add(Lifetime));
        stored.IsRevoked.Should().BeFalse();
    }

    [Fact]
    public async Task RefreshAsync_ActiveToken_RotatesAndPersistsSingleUseChain()
    {
        // Arrange
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out var logger);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        clock.Advance(TimeSpan.FromHours(1));
        var rotatedAt = clock.UtcNow.UtcDateTime;

        // Act
        var result = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(RefreshOutcome.Rotated);
        result.Succeeded.Should().BeTrue();
        result.Tokens!.RefreshToken.Should().NotBe(login.RefreshToken);
        result.Tokens.FamilyId.Should().Be(login.FamilyId);

        var family = await database.TokensInFamilyAsync(login.FamilyId);
        family.Should().HaveCount(2);

        var consumed = family.Single(token => token.Token == login.RefreshTokenHash);
        consumed.RevokedAt.Should().Be(rotatedAt);
        consumed.ReplacedByToken.Should().Be(result.Tokens.RefreshTokenHash);
        consumed.WasRotated.Should().BeTrue();

        var replacement = family.Single(token => token.Token == result.Tokens.RefreshTokenHash);
        replacement.IsRevoked.Should().BeFalse();
        replacement.ExpiresAt.Should().Be(rotatedAt.Add(Lifetime));

        LoggedSecurityEvents(logger).Should().BeEmpty();
    }

    [Fact]
    public async Task RefreshAsync_ReplacementToken_CanBeRotatedAgainWithinSameFamily()
    {
        // Arrange
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        var second = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);

        // Act
        var third = await sut.RefreshAsync(second.Tokens!.RefreshToken, CancellationToken.None);

        // Assert
        third.Outcome.Should().Be(RefreshOutcome.Rotated);
        var family = await database.TokensInFamilyAsync(login.FamilyId);
        family.Should().HaveCount(3);
        family.Count(token => !token.IsRevoked).Should().Be(1, "exactly one token per family is ever usable");
        family.Single(token => !token.IsRevoked).Token.Should().Be(third.Tokens!.RefreshTokenHash);
    }

    // ── Reuse detection and family revocation ─────────────────────────────────

    [Fact]
    public async Task RefreshAsync_ConsumedTokenReused_RevokesWholeFamilyAndLogsSecurityEvent()
    {
        // Arrange
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out var logger);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(10));
        var rotatedAt = clock.UtcNow.UtcDateTime;
        var rotation = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(5));
        var reusedAt = clock.UtcNow.UtcDateTime;
        var tokenCountBeforeReuse = await database.CountTokensAsync();

        // Act: the already-redeemed login token is presented again.
        var result = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);

        // Assert: rejected, no new token issued or stored.
        result.Outcome.Should().Be(RefreshOutcome.ReuseDetected);
        result.Tokens.Should().BeNull();
        (await database.CountTokensAsync()).Should().Be(tokenCountBeforeReuse);

        // Assert: the legitimate replacement is revoked too (family-wide), stamped by the clock.
        var family = await database.TokensInFamilyAsync(login.FamilyId);
        family.Should().OnlyContain(token => token.IsRevoked);
        var replacement = family.Single(token => token.Token == rotation.Tokens!.RefreshTokenHash);
        replacement.RevokedAt.Should().Be(reusedAt);
        replacement.ReplacedByToken.Should().BeNull("family revocation is not a rotation");

        // Assert: the audit chain of the reused token is preserved, not overwritten.
        var reused = family.Single(token => token.Token == login.RefreshTokenHash);
        reused.RevokedAt.Should().Be(rotatedAt);
        reused.ReplacedByToken.Should().Be(rotation.Tokens!.RefreshTokenHash);

        // Assert: one warning with the reuse event id, carrying ids but no secrets.
        var securityEvent = LoggedSecurityEvents(logger).Should().ContainSingle().Subject;
        securityEvent.Level.Should().Be(LogLevel.Warning);
        securityEvent.EventId.Should().Be(RefreshTokenService.RefreshTokenReuseDetected);
        securityEvent.Message.Should().Contain($"UserId: {user.Id}").And.Contain(login.FamilyId.ToString());
        securityEvent.Message.Should().NotContain(login.RefreshToken).And.NotContain(login.RefreshTokenHash);
    }

    [Fact]
    public async Task RefreshAsync_AfterReuseDetected_LegitimateReplacementIsRejectedForcingLogin()
    {
        // Arrange
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        var rotation = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);
        await sut.RefreshAsync(login.RefreshToken, CancellationToken.None); // attacker replays

        // Act: the real user now tries the replacement they legitimately hold.
        var result = await sut.RefreshAsync(rotation.Tokens!.RefreshToken, CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(RefreshOutcome.RevokedToken);
        result.Succeeded.Should().BeFalse();
        (await database.TokensInFamilyAsync(login.FamilyId)).Should().HaveCount(2);
    }

    [Fact]
    public async Task RefreshAsync_EarlierTokenInChainReused_RevokesEveryActiveTokenInFamily()
    {
        // Arrange: A → B → C, then A is replayed.
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);
        var tokenA = await sut.StartSessionAsync(user, CancellationToken.None);
        var tokenB = (await sut.RefreshAsync(tokenA.RefreshToken, CancellationToken.None)).Tokens!;
        var tokenC = (await sut.RefreshAsync(tokenB.RefreshToken, CancellationToken.None)).Tokens!;

        // Act
        var result = await sut.RefreshAsync(tokenA.RefreshToken, CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(RefreshOutcome.ReuseDetected);
        (await database.FindByHashAsync(tokenC.RefreshTokenHash))!.IsRevoked.Should().BeTrue();
        (await sut.RefreshAsync(tokenC.RefreshToken, CancellationToken.None))
            .Outcome.Should().Be(RefreshOutcome.RevokedToken);
    }

    [Fact]
    public async Task RefreshAsync_ReuseDetectedInOneFamily_LeavesUsersOtherSessionsActive()
    {
        // Arrange: two independent logins (e.g. laptop and phone) for the same user.
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);
        var compromised = await sut.StartSessionAsync(user, CancellationToken.None);
        var otherSession = await sut.StartSessionAsync(user, CancellationToken.None);
        await sut.RefreshAsync(compromised.RefreshToken, CancellationToken.None);

        // Act
        var reuse = await sut.RefreshAsync(compromised.RefreshToken, CancellationToken.None);

        // Assert
        reuse.Outcome.Should().Be(RefreshOutcome.ReuseDetected);
        otherSession.FamilyId.Should().NotBe(compromised.FamilyId);
        (await database.FindByHashAsync(otherSession.RefreshTokenHash))!.IsRevoked.Should().BeFalse();
        (await sut.RefreshAsync(otherSession.RefreshToken, CancellationToken.None))
            .Outcome.Should().Be(RefreshOutcome.Rotated);
    }

    [Fact]
    public async Task RefreshAsync_TokenConsumedByConcurrentRequest_TreatsAsReuseAndRevokesFamily()
    {
        // Arrange: between this request's lookup and its conditional UPDATE, another
        // request rotates the same token (simulated by an interceptor on the UPDATE).
        var race = new ConsumeBeforeUpdateInterceptor(replacedBy: "concurrent-winner-hash");
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer, race);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out var logger);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        race.Arm(database, login.RefreshTokenHash, clock.UtcNow.UtcDateTime);

        // Act
        var result = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);

        // Assert
        race.WasTriggered.Should().BeTrue();
        result.Outcome.Should().Be(RefreshOutcome.ConcurrentReuseDetected);
        result.Tokens.Should().BeNull();
        var family = await database.TokensInFamilyAsync(login.FamilyId);
        family.Should().ContainSingle("the losing request must not insert its replacement");
        family[0].ReplacedByToken.Should().Be("concurrent-winner-hash");
        LoggedSecurityEvents(logger).Should().ContainSingle()
            .Which.EventId.Should().Be(RefreshTokenService.ConcurrentRefreshTokenReuseDetected);
    }

    [Fact]
    public async Task RefreshAsync_TokenLoggedOutByConcurrentRequest_RejectsWithoutReuseEvent()
    {
        // Arrange: the competing request revokes without a replacement (a logout).
        var race = new ConsumeBeforeUpdateInterceptor(replacedBy: null);
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer, race);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out var logger);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        race.Arm(database, login.RefreshTokenHash, clock.UtcNow.UtcDateTime);

        // Act
        var result = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);

        // Assert
        race.WasTriggered.Should().BeTrue();
        result.Outcome.Should().Be(RefreshOutcome.ConcurrentlyInvalidated);
        (await database.TokensInFamilyAsync(login.FamilyId)).Should().ContainSingle();
        LoggedSecurityEvents(logger).Should().BeEmpty();
    }

    [Fact]
    public async Task RefreshAsync_TokenRowDeletedByConcurrentRequest_RejectsWithoutReuseEvent()
    {
        // Arrange: the row vanishes before the conditional UPDATE (e.g. the user is
        // deleted concurrently and the FK cascade removes their tokens).
        var race = new ConsumeBeforeUpdateInterceptor(replacedBy: null, deleteRow: true);
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer, race);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out var logger);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        race.Arm(database, login.RefreshTokenHash, clock.UtcNow.UtcDateTime);

        // Act
        var result = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);

        // Assert
        race.WasTriggered.Should().BeTrue();
        result.Outcome.Should().Be(RefreshOutcome.ConcurrentlyInvalidated);
        result.Tokens.Should().BeNull();
        (await database.CountTokensAsync()).Should().Be(0, "no replacement may be inserted");
        LoggedSecurityEvents(logger).Should().BeEmpty();
    }

    // ── Other rejection paths ─────────────────────────────────────────────────

    [Theory]
    [InlineData("")]
    [InlineData("not-a-refresh-token")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.e30.ZRrHA1JJJW8opsbCGfG_HACGpVUMN_a9IV7pAx_Zmeo")]
    public async Task RefreshAsync_UnknownOrMalformedToken_RejectsAndChangesNothing(string presented)
    {
        // Arrange
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out var logger);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);

        // Act
        var result = await sut.RefreshAsync(presented, CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(RefreshOutcome.UnknownToken);
        result.Tokens.Should().BeNull();
        (await database.CountTokensAsync()).Should().Be(1);
        (await database.FindByHashAsync(login.RefreshTokenHash))!.IsRevoked.Should().BeFalse();
        LoggedSecurityEvents(logger).Should().BeEmpty();
    }

    [Fact]
    public async Task RefreshAsync_StoredHashPresentedInsteadOfRawToken_IsRejected()
    {
        // Arrange: an attacker who leaked the RefreshTokens table only has hashes.
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);

        // Act
        var result = await sut.RefreshAsync(login.RefreshTokenHash, CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(RefreshOutcome.UnknownToken);
        (await database.FindByHashAsync(login.RefreshTokenHash))!.IsRevoked.Should().BeFalse();
    }

    [Fact]
    public async Task RefreshAsync_LoggedOutToken_RejectsWithoutTreatingAsReuse()
    {
        // Arrange: same family holds the logged-out token and an untouched sibling.
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out var logger);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        await using (var seed = database.NewContext())
        {
            seed.RefreshTokens.Add(new RefreshToken(
                "sibling-hash", user.Id, login.FamilyId, LoginTime.UtcDateTime.Add(Lifetime)));
            await seed.SaveChangesAsync();
        }
        await sut.RevokeAsync(login.RefreshToken, CancellationToken.None);

        // Act
        var result = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(RefreshOutcome.RevokedToken);
        (await database.FindByHashAsync("sibling-hash"))!.IsRevoked.Should().BeFalse(
            "a logged-out token was never rotated, so it is not evidence of theft");
        LoggedSecurityEvents(logger).Should().BeEmpty();
    }

    [Fact]
    public async Task RefreshAsync_UserNoLongerExists_RejectsWithoutConsumingToken()
    {
        // Arrange: a token row whose user id does not exist (user deleted).
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var clock = new FakeClock { UtcNow = LoginTime };
        const string raw = "orphaned-raw-token";
        await database.AddOrphanedTokenAsync(new RefreshToken(
            TokenService.HashRefreshToken(raw), 999, Guid.NewGuid(), LoginTime.UtcDateTime.Add(Lifetime)));
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);

        // Act
        var result = await sut.RefreshAsync(raw, CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(RefreshOutcome.UnknownUser);
        (await database.FindByHashAsync(TokenService.HashRefreshToken(raw)))!.IsRevoked.Should().BeFalse();
        (await database.CountTokensAsync()).Should().Be(1);
    }

    [Fact]
    public async Task RevokeAsync_ActiveToken_StampsRevokedAtFromClockAndRejectsSecondLogout()
    {
        // Arrange
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        clock.Advance(TimeSpan.FromDays(2));

        // Act
        var first = await sut.RevokeAsync(login.RefreshToken, CancellationToken.None);
        var second = await sut.RevokeAsync(login.RefreshToken, CancellationToken.None);

        // Assert
        first.Should().BeTrue();
        second.Should().BeFalse();
        var stored = await database.FindByHashAsync(login.RefreshTokenHash);
        stored!.RevokedAt.Should().Be(LoginTime.UtcDateTime.AddDays(2));
        stored.ReplacedByToken.Should().BeNull();
    }

    [Fact]
    public async Task RevokeAsync_UnknownToken_ReturnsFalse()
    {
        // Arrange
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);

        // Act
        var result = await sut.RevokeAsync("never-issued", CancellationToken.None);

        // Assert
        result.Should().BeFalse();
    }

    // ── Time-dependent behaviour (FakeClock only, no real waiting) ────────────

    [Theory]
    [InlineData(-TimeSpan.TicksPerDay, RefreshOutcome.Rotated)]     // a day before expiry
    [InlineData(-1L, RefreshOutcome.Rotated)]                      // one tick before expiry
    [InlineData(0L, RefreshOutcome.ExpiredToken)]                  // exactly at expiry
    [InlineData(1L, RefreshOutcome.ExpiredToken)]                  // one tick after expiry
    [InlineData(TimeSpan.TicksPerDay, RefreshOutcome.ExpiredToken)] // a day after expiry
    public async Task RefreshAsync_ClockRelativeToSevenDayExpiry_AcceptsOnlyBeforeExpiry(
        long ticksFromExpiry, RefreshOutcome expected)
    {
        // Arrange
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        clock.UtcNow = LoginTime + Lifetime + TimeSpan.FromTicks(ticksFromExpiry);

        // Act
        var result = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(expected);
        var family = await database.TokensInFamilyAsync(login.FamilyId);
        family.Should().HaveCount(expected == RefreshOutcome.Rotated ? 2 : 1);
    }

    [Fact]
    public async Task RefreshAsync_SameTokenAsClockMoves_OutcomeFollowsInjectedClock()
    {
        // Arrange
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        clock.Advance(Lifetime);

        // Act
        var atExpiry = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);
        clock.Advance(-TimeSpan.FromSeconds(1));
        var oneSecondEarlier = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);

        // Assert: only the fake clock changed between the two calls.
        atExpiry.Outcome.Should().Be(RefreshOutcome.ExpiredToken);
        oneSecondEarlier.Outcome.Should().Be(RefreshOutcome.Rotated);
    }

    [Fact]
    public async Task RefreshAsync_ClockYearsBeforeRealTime_UsesInjectedClockNotSystemTime()
    {
        // Arrange: by real system time this 2001 token expired decades ago.
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        clock.Advance(TimeSpan.FromDays(3));

        // Act
        var result = await sut.RefreshAsync(login.RefreshToken, CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(RefreshOutcome.Rotated);
        var replacement = await database.FindByHashAsync(result.Tokens!.RefreshTokenHash);
        replacement!.ExpiresAt.Should().Be(new DateTime(2001, 1, 11, 12, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task RefreshAsync_ReplacementAfterOriginalExpiry_HasItsOwnSevenDayWindow()
    {
        // Arrange: rotate on day 6, then move past the original token's day-7 expiry.
        await using var database = await SecurityTestDatabase.CreateAsync(sqlServer);
        var user = await database.AddUserAsync("alice@example.com");
        var clock = new FakeClock { UtcNow = LoginTime };
        await using var context = database.NewContext();
        var sut = CreateService(context, clock, out _);
        var login = await sut.StartSessionAsync(user, CancellationToken.None);
        clock.Advance(TimeSpan.FromDays(6));
        var replacement = (await sut.RefreshAsync(login.RefreshToken, CancellationToken.None)).Tokens!;
        clock.Advance(TimeSpan.FromDays(2)); // day 8: original window is over

        // Act
        var result = await sut.RefreshAsync(replacement.RefreshToken, CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(RefreshOutcome.Rotated);
        (await database.FindByHashAsync(replacement.RefreshTokenHash))!.ExpiresAt
            .Should().Be(LoginTime.UtcDateTime.AddDays(13));
    }

    // ── Helpers (construction only; each test arranges its own state) ─────────

    private static RefreshTokenService CreateService(
        ApplicationDbContext context, FakeClock clock, out ILogger securityLogger)
    {
        var tokenService = new TokenService(Options.Create(new JwtOptions
        {
            Issuer = "unit-tests",
            Audience = "unit-tests",
            Key = "unit-test-signing-key-that-is-at-least-256-bits",
            AccessTokenLifetime = TimeSpan.FromMinutes(15)
        }));

        securityLogger = Substitute.For<ILogger>();
        var loggerFactory = Substitute.For<ILoggerFactory>();
        loggerFactory.CreateLogger(RefreshTokenService.SecurityLogCategory).Returns(securityLogger);

        return new RefreshTokenService(context, tokenService, clock, loggerFactory);
    }

    private sealed record LoggedEvent(LogLevel Level, EventId EventId, string Message);

    // Reads ILogger.Log<TState>(level, eventId, state, exception, formatter) calls off the substitute.
    private static List<LoggedEvent> LoggedSecurityEvents(ILogger logger) =>
        logger.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(ILogger.Log))
            .Select(call =>
            {
                var args = call.GetArguments();
                var message = (string)((Delegate)args[4]!).DynamicInvoke(args[2], args[3])!;
                return new LoggedEvent((LogLevel)args[0]!, (EventId)args[1]!, message);
            })
            .ToList();

    /// <summary>
    /// Simulates a competing request: just before this request's conditional
    /// UPDATE runs, the same row is revoked (with or without a replacement) or deleted.
    /// The competing change is committed on its own connection, outside this
    /// request's open transaction, as a second API request would do it.
    /// </summary>
    private sealed class ConsumeBeforeUpdateInterceptor(string? replacedBy, bool deleteRow = false) : DbCommandInterceptor
    {
        private SecurityTestDatabase? _database;
        private string? _tokenHash;
        private DateTime _revokedAt;

        public bool WasTriggered { get; private set; }

        public void Arm(SecurityTestDatabase database, string tokenHash, DateTime revokedAt)
        {
            _database = database;
            _revokedAt = revokedAt;
            _tokenHash = tokenHash;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            // EF Core on SQL Server: UPDATE [r] SET ... FROM [RefreshTokens] AS [r] ...
            // Exchange disarms first, so the competing UPDATE does not trigger this again.
            var tokenHash =
                command.CommandText.StartsWith("UPDATE ", StringComparison.Ordinal) &&
                command.CommandText.Contains("FROM [RefreshTokens]", StringComparison.Ordinal)
                    ? Interlocked.Exchange(ref _tokenHash, null)
                    : null;

            if (tokenHash is not null)
            {
                command.Transaction.Should().NotBeNull("the conditional UPDATE belongs to the rotation transaction");

                await using var competing = _database!.NewContext();
                var row = competing.RefreshTokens.Where(token => token.Token == tokenHash);
                var changed = deleteRow
                    ? await row.ExecuteDeleteAsync(cancellationToken)
                    : await row.ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(token => token.RevokedAt, (DateTime?)_revokedAt)
                            .SetProperty(token => token.ReplacedByToken, replacedBy),
                        cancellationToken);

                WasTriggered = changed == 1;
            }

            return result;
        }
    }
}
