# Day 3 — xUnit Unit Testing (corrected submission)

| | |
|---|---|
| Test project | `Day2-JWT-Auth/Quotes.Tests.Unit` (xUnit 2.9.3, FluentAssertions 8.11.0, NSubstitute 6.2.0, coverlet.collector 6.0.4) |
| Production project | `Day2-JWT-Auth/QuotesApi` (.NET 10) |
| Evidence | `Day3/XUnitUnitTesting/Evidence/` |
| Verified run | 2026-12-20 18:08 +05:30, Release configuration, SDK 11.0.101 |

## Mentor feedback and how each point is addressed

> "The testing foundation is good, but mandatory security workflow testing and fake-clock testing remain incomplete. The 36 test cases were counted from the submitted source code; successful execution and actual branch coverage have not been independently verified."

### 1. Security workflow testing (refresh-token reuse detection)

**Gap:** the refresh, rotation and reuse-detection logic lived inline in the `/api/auth/refresh` endpoint lambda. The unit tests could only cover isolated `RefreshToken` entity methods (`Revoke`, `WasRotated`), not the workflow itself.

**Correction:** the existing endpoint logic was moved unchanged into `QuotesApi/Auth/RefreshTokenService.cs` (see "Production change" below). `RefreshTokenServiceTests` now drives the **real** service, **real** `TokenService` (SHA-256 hashing, CSPRNG tokens) and **real EF Core persistence** on a private SQLite `:memory:` database per test (`SecurityTestDatabase`). Assertions read persisted state through a fresh `DbContext`, not tracked memory. Only the logger is substituted (NSubstitute), because the logger is where the security event leaves the service.

| Workflow step | Test(s) in `RefreshTokenServiceTests` |
|---|---|
| Login starts a family, only the hash is stored | `StartSessionAsync_AuthenticatedUser_PersistsOnlyHashExpiringSevenDaysFromClock` |
| Valid refresh → rotation (old revoked + linked, replacement active) | `RefreshAsync_ActiveToken_RotatesAndPersistsSingleUseChain`, `RefreshAsync_ReplacementToken_CanBeRotatedAgainWithinSameFamily` |
| Reuse of a consumed token → detected, whole family revoked, security event logged, audit chain kept | `RefreshAsync_ConsumedTokenReused_RevokesWholeFamilyAndLogsSecurityEvent` |
| After reuse, the legitimate holder is forced to log in again | `RefreshAsync_AfterReuseDetected_LegitimateReplacementIsRejectedForcingLogin` |
| Reuse of an earlier token in an A→B→C chain | `RefreshAsync_EarlierTokenInChainReused_RevokesEveryActiveTokenInFamily` |
| Revocation is limited to the compromised family | `RefreshAsync_ReuseDetectedInOneFamily_LeavesUsersOtherSessionsActive` |
| Race: a concurrent request rotates / logs out / deletes the token between lookup and conditional UPDATE | `RefreshAsync_TokenConsumedByConcurrentRequest_TreatsAsReuseAndRevokesFamily`, `RefreshAsync_TokenLoggedOutByConcurrentRequest_RejectsWithoutReuseEvent`, `RefreshAsync_TokenRowDeletedByConcurrentRequest_RejectsWithoutReuseEvent` |
| Logout is not treated as theft | `RefreshAsync_LoggedOutToken_RejectsWithoutTreatingAsReuse`, `RevokeAsync_*` |
| Unknown / malformed / hash-instead-of-raw / orphaned-user tokens | `RefreshAsync_UnknownOrMalformedToken_RejectsAndChangesNothing` (3 cases), `RefreshAsync_StoredHashPresentedInsteadOfRawToken_IsRejected`, `RefreshAsync_UserNoLongerExists_RejectsWithoutConsumingToken` |

### 2. Fake-clock testing

**Gap:** `IClock` existed, but the time-dependent refresh-token logic was not in a class the unit tests could construct with a fake clock.

**Correction:** `RefreshTokenService` takes `IClock` through its constructor (DI registers `SystemClock` in production). The tests inject `FakeClock` (`Quotes.Tests.Unit/FakeClock.cs`) and move only that clock:

| Scenario | Test |
|---|---|
| 1 day before, 1 tick before, **exactly at**, 1 tick after, 1 day after the 7-day expiry | `RefreshAsync_ClockRelativeToSevenDayExpiry_AcceptsOnlyBeforeExpiry` (5 `[InlineData]` cases) |
| Same token, same DB; only the clock moves → outcome flips (Expired ↔ Rotated) | `RefreshAsync_SameTokenAsClockMoves_OutcomeFollowsInjectedClock` |
| Clock set to 2001: passes only if the service reads `IClock`, not `DateTime.UtcNow` | `RefreshAsync_ClockYearsBeforeRealTime_UsesInjectedClockNotSystemTime` |
| Advancing past the original expiry: the replacement has its own 7-day window | `RefreshAsync_ReplacementAfterOriginalExpiry_HasItsOwnSevenDayWindow` |
| `RevokedAt`, `ExpiresAt` and family-revocation timestamps equal the fake clock's value | asserted in the rotation, reuse and `RevokeAsync` tests |

No test sleeps or waits. The only test that reads real time is `SystemClockTests`, whose whole purpose is to check the production clock.

### 3. Actual execution and branch coverage (verified, not counted from source)

All numbers below come from the saved run outputs in `Evidence/`.

**Unit tests** (`Evidence/02-test-run-console.txt`, `Evidence/Quotes.Tests.Unit.trx`)

| | |
|---|---|
| Total / Passed / Failed / Skipped | **105 / 105 / 0 / 0** (71 test methods; theories expand to 105 cases) |
| `dotnet test` reported total time | **5.9023 s** (TRX start→finish 18:08:04.03 → 18:08:09.96) |
| Wall-clock of the `dotnet test` command | 8.34 s (includes host start-up and coverage instrumentation) |

Executed cases per class: QuoteTests 42 · RefreshTokenServiceTests 26 · JwtOptionsTests 13 · RefreshTokenTests 10 · TokenServiceTests 7 · CollectionNameFormatterTests 3 · ResultTests 3 · SystemClockTests 1.

**Coverage** (`Evidence/coverage.cobertura.xml`, HTML report `Evidence/coverage-report/index.html`, per-class table `Evidence/04-coverage-unit-scope.txt`)

| Production class under unit test | Line | Branch |
|---|---|---|
| `Auth.RefreshTokenService` (security workflow + clock) | 110/110 (100%) | 20/20 (100%) |
| `Models.Quote` (`Quote.Create` factory, validation) | 32/33 (97.0%) | 24/24 (100%) |
| `Models.RefreshToken` | 20/21 (95.2%) | 6/6 (100%) |
| `Auth.TokenService` | 37/37 (100%) | 2/2 (100%) |
| `Auth.JwtOptions` (options validator) | 9/9 (100%) | 2/2 (100%) |
| `Models.Result<T>`, `DomainError`, `User`, `SystemClock`, `CollectionNameFormatter` | 22/22 (100%) | 2/2 (100%) |
| **Total, unit-test scope** | **230/232 (99.1%)** | **56/56 (100%)** |

The two uncovered lines are EF-Core-only code: the private parameterless constructor of `Quote` and the `User` navigation-property setter of `RefreshToken`. Unit tests cannot reach either.

**This table is scoped coverage, not whole-project coverage.** The scope is exactly these ten production classes, the ones `Quotes.Tests.Unit` targets: `Auth.RefreshTokenService`, `Auth.TokenService`, `Auth.JwtOptions`, `Models.Quote`, `Models.RefreshToken`, `Models.Result<T>`, `Models.DomainError`, `Models.User`, `Infrastructure.SystemClock` and `Infrastructure.CollectionNameFormatter`. These classes are outside the scoped table even though the unit tests execute them:

* The records `Auth.IssuedTokens` (6/6 lines) and `Auth.RefreshResult` (2/2 lines). Neither has any branches, so adding them would not change the 56/56 branch figure.
* `Data.ApplicationDbContext` (98/100 lines, no branches).

The per-class figures were computed by `Evidence/tools/coverage-scope.py` from `coverage.cobertura.xml`. They were also cross-checked against ReportGenerator's own per-class numbers for the same file, and both give 230/232 lines and 56/56 branches. All 56 branches covered anywhere in the assembly fall inside this scope.

**Whole-assembly coverage (all of `QuotesApi`, Migrations excluded)** comes from the same run. Two tools read the same `coverage.cobertura.xml` and report slightly different totals, because they count coverable lines and branches differently:

| Source | Line | Branch |
|---|---|---|
| ReportGenerator (`Evidence/coverage-report/Summary.txt`, `index.html`) | 17.4% (336/1923) | 11.4% (56/488) |
| Raw Cobertura header written by coverlet (`coverage.cobertura.xml`, `line-rate`/`branch-rate`) | 17.94% (336/1872) | 10.52% (56/532) |

The covered counts are the same (336 lines, 56 branches); only the denominators differ. Whole-assembly coverage is low because `Program`, endpoints, middleware, repositories, telemetry and generated code are host/integration concerns. `Quotes.Tests.Integration` covers them; the unit suite does not target them.

*Earlier observed result, no preserved evidence:* during the correction work, an earlier coverage run was observed to have one partial branch in `RefreshTokenService` (3/4 at the concurrent-invalidation check: the case where the row disappears). A test was then added for it (`RefreshAsync_TokenRowDeletedByConcurrentRequest_RejectsWithoutReuseEvent`). That earlier run's output was overwritten and is **not** in `Evidence/`, so this statement cannot be independently verified. All figures in this README come only from the final run saved in `Evidence/`.

**Regression check** (`Evidence/03-regression-integration-tests.txt`): production code changed, so the existing endpoint/integration suite (`Quotes.Tests.Integration`, WebApplicationFactory + SQL Server via Testcontainers) was re-run in Release. **21 / 21 passed, 0 failed**, including `RefreshTokenSqlServerTests.RotationAndReuse_OnSqlServer_RevokesEveryTokenInFamily` and `ConcurrentRefreshWithSameToken_OnSqlServer_OnlyOneWinsAndFamilyIsRevoked`, which exercise the same service through the HTTP endpoints.

What `03-regression-integration-tests.txt` does and does not contain:

* **The build section is not a complete build log.** The build output was piped through `tail -8`, so only its final eight lines are kept: four of the NU1903 warning lines, the `28 Warning(s)` / `0 Error(s)` summary and `Time Elapsed`.
* The `dotnet test` section had ASP.NET/EF Core application log lines (`info:`/`dbug:`/`warn:` and their indented continuation lines) filtered out. Test result lines, the summary (`Total tests: 21`, `Passed: 21`, `Total time: 31.1353 Seconds`) and the exit code are unfiltered.
* The "Note: … were filtered out …" line at the top of the file was inserted **after** the run finished. It is an annotation, not command output.

## Production change (why, and what was preserved)

* **Why:** the refresh/rotation/reuse and expiry logic was written inline in the minimal-API endpoint lambdas. It could only be reached over HTTP: the existing integration tests could drive it with a `FakeClock` through `IntegrationWebApplicationFactory`, but no unit test could construct it directly. Mentor items 1 and 2 ask for unit-level tests of this workflow with a fake clock, which requires a class that tests can construct directly.
* **What:** new `QuotesApi/Auth/RefreshTokenService.cs` contains the existing logic: lookup by hash, revoked/rotated check, family revocation with a `SECURITY EVENT` warning (EventIds 4001/4002), 7-day expiry, and conditional-UPDATE rotation in a transaction. `IClock` was not newly introduced: the original `/login`, `/refresh` and `/logout` endpoints already took `IClock` as an injected parameter and read refresh-token times from it. The service takes the same `IClock` through its constructor, so time handling is unchanged. The extraction was done only to make the refresh-token security and expiry logic unit-testable on its own. `AuthenticationExtensions` registers it as scoped. `AuthEndpointExtensions` `/login`, `/refresh` and `/logout` delegate to it.
* **Preserved:** routes, request/response contracts and status codes (every refresh rejection is still a plain 401), JWT issuance/validation, authorization policies, persistence schema (no migration), and the public `SecurityLogCategory` / EventId members on `AuthEndpointExtensions`, which now forward to the service. Verified by the 21/21 integration run.

## Three representative tests (Arrange–Act–Assert, FluentAssertions)

**Validator / factory — `QuoteTests`**
```csharp
[Theory]
[InlineData(Quote.MaxAuthorLength - 1, true)]
[InlineData(Quote.MaxAuthorLength, true)]
[InlineData(Quote.MaxAuthorLength + 1, false)]
public void Create_AuthorLengthAroundMaximum_AcceptsUpToMaximum(int length, bool expectedSuccess)
{
    // Arrange
    var author = new string('A', length);

    // Act
    var result = Quote.Create(author, "Valid quote");

    // Assert
    result.IsSuccess.Should().Be(expectedSuccess);
}
```

**Security workflow — `RefreshTokenServiceTests`**
```csharp
[Fact]
public async Task RefreshAsync_ConsumedTokenReused_RevokesWholeFamilyAndLogsSecurityEvent()
{
    // Arrange
    await using var database = await SecurityTestDatabase.CreateAsync();
    var user = await database.AddUserAsync("alice@example.com");
    var clock = new FakeClock(LoginTime);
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
```
*(Copied verbatim from `Day2-JWT-Auth/Quotes.Tests.Unit/RefreshTokenServiceTests.cs`; only the class-level indentation is removed.)*

**Fake clock — `RefreshTokenServiceTests`**
```csharp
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
    await using var database = await SecurityTestDatabase.CreateAsync();
    var user = await database.AddUserAsync("alice@example.com");
    var clock = new FakeClock(LoginTime);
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
```
*(Copied verbatim from `Day2-JWT-Auth/Quotes.Tests.Unit/RefreshTokenServiceTests.cs`; only the class-level indentation is removed.)*

## Conventions

* One test class per production class. `FakeClock` and `SecurityTestDatabase` are test helpers, not test classes.
* `Method_StateUnderTest_ExpectedBehavior` naming, explicit `// Arrange // Act // Assert` sections, FluentAssertions only.
* No `SetUp`-style shared fixtures: each test builds its own database, clock and service. `CreateService` only wires constructor arguments.
* `[Theory]` + `[InlineData]` for boundary and parameterized cases.

## Reproduce

```powershell
cd C:\Users\HP\Desktop\ThinkSchool
dotnet build Day2-JWT-Auth/Quotes.Tests.Unit/Quotes.Tests.Unit.csproj -c Release
dotnet test  Day2-JWT-Auth/Quotes.Tests.Unit/Quotes.Tests.Unit.csproj -c Release --no-build --collect "XPlat Code Coverage"
reportgenerator -reports:<path-to>/coverage.cobertura.xml -targetdir:coverage-report -reporttypes:"Html;TextSummary"
python Day3/XUnitUnitTesting/Evidence/tools/coverage-scope.py <path-to>/coverage.cobertura.xml
```
The exact commands used, including the coverlet include/exclude settings, are at the top of each evidence file.

## Evidence index

| File | Contents |
|---|---|
| `Evidence/01-restore-build.txt` | restore + clean Release build (0 errors) |
| `Evidence/02-test-run-console.txt` | full `dotnet test` console output, 105/105 passed, timings |
| `Evidence/Quotes.Tests.Unit.trx` | machine-readable results of the same run |
| `Evidence/coverage.cobertura.xml` | raw coverlet coverage of the same run |
| `Evidence/coverage-report/` | ReportGenerator HTML report + `Summary.txt` |
| `Evidence/04-coverage-unit-scope.txt` | per-class line/branch table for the unit-test scope |
| `Evidence/03-regression-integration-tests.txt` | endpoint/integration regression run, 21/21 passed (build section: last 8 lines only; app log lines filtered; filter note added after the run) |
| `Evidence/tools/coverage-scope.py` | script that produced `04-coverage-unit-scope.txt` |

## Known warnings / limitations

* NU1903 advisories (`Microsoft.OpenApi` 2.0.0; `System.Security.Cryptography.Xml` 9.0.0 in the SQL Server migrations project) predate this task and were left alone.
* FluentAssertions 8 prints its Xceed community-licence notice during the run.
* SQLite `:memory:` is used for unit-level persistence. SQL-Server-specific behaviour of the same workflow is covered by `RefreshTokenSqlServerTests` in the integration suite (Docker required).
* `TokenService` stamps JWT `iat/nbf/exp` with system time on purpose (the bearer handler validates against system time). Only refresh-token times come from `IClock`.
